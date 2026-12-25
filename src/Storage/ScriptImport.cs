using Microsoft.Data.Sqlite;
using TVS.Application;
using TVS.Core;

namespace TVS.Storage;

public sealed partial class LocalStore
{
    private sealed record Mapping(Guid? Character, ScriptVersion? Revision);

    public ImportPreview PreviewImport(Guid projectId, Guid characterId, string folder, ImportRow[] rows,
        CancellationToken cancellation) =>
        Access(Folder(projectId), projectId, false, false, (db, _) =>
        {
            RequireCharacter(db, projectId, characterId);
            var profileVersion = GetProfileVersion(db, projectId, characterId);
            return new ImportPreview(projectId, characterId, folder,
                rows.Select(row => CheckRow(db, projectId, characterId, profileVersion, folder, row, cancellation)).ToArray());
        });

    public void Import(ImportPreview preview, CancellationToken cancellation)
    {
        if (!preview.CanCommit) throw new ImportException(ImportProblem.InvalidManifest);
        Guid project = preview.ProjectId, character = preview.CharacterId;
        string originals = Originals(project);
        Access(Folder(project), project, false, true, (db, _) =>
        {
            RequireCharacter(db, project, character);
            var profileVersion = GetProfileVersion(db, project, character);
            var created = new List<string>();
            var session = Guid.NewGuid();
            try
            {
                PrivateDirectory(originals);
                foreach (var row in preview.Rows)
                {
                    var current = CheckRow(db, project, character, profileVersion, preview.Directory,
                        new(row.Number, row.Source), cancellation);
                    // A previous row in this same batch can add a different variant or language.
                    if (current != row) throw new ImportException(current.Problem ?? ImportProblem.StalePreview);
                    Guid revision = SaveRevision(db, project, character, row);
                    if (row.Audio == ImportAudio.New)
                    {
                        SaveOriginal(originals, preview.Directory, row.Source.Wav!, row.Wave!, created, cancellation);
                        SaveTake(db, project, revision, profileVersion, session, row.Wave!);
                    }
                }
                cancellation.ThrowIfCancellationRequested();
                return true;
            }
            catch
            {
                // SQL rolls back on disposal. If Commit itself fails, keep the files for
                // inspection because the outcome may be uncertain.
                foreach (string file in created) TryDelete(file);
                throw;
            }
        });
    }

    private ImportRow CheckRow(SqliteConnection db, Guid project, Guid character, Guid? profileVersion,
        string folder, ImportRow row, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (row.Problem is not null) return row;
        var source = row.Source;
        var mapping = Locate(db, project, source.Key);
        if (mapping.Character is { } owner && owner != character)
            return row with { Problem = ImportProblem.WrongCharacter };

        var latest = mapping.Revision;
        var text = latest is null ? ImportText.New :
            (latest.Text, latest.Status, latest.Direction) == (source.Text, source.Status, source.Direction)
                ? ImportText.Unchanged : ImportText.Revision;
        row = row with { Text = text, RevisionId = latest?.Id, ProfileVersionId = profileVersion };
        if (source.Wav is not { } wave) return row;
        try
        {
            using var input = File.OpenRead(ResolveSource(folder, wave));
            var metadata = WaveReader.Inspect(input, token);
            string stored = OriginalPath(Originals(project), metadata.Sha256);
            bool alreadyTracked = Scalar(db, "SELECT 1 FROM wave_originals WHERE project_id=$p AND sha256=$sha",
                ("$p", project), ("$sha", metadata.Sha256)) is not null;
            if ((alreadyTracked || File.Exists(stored)) && CheckOriginal(stored, metadata, token: token) != MediaState.Verified)
                return row with { Wave = metadata, Problem = ImportProblem.DamagedOriginal };

            bool knownTake = text == ImportText.Unchanged && Scalar(db, """
                SELECT 1 FROM takes t JOIN take_originals a ON a.project_id=t.project_id AND a.take_id=t.id
                WHERE t.project_id=$p AND t.revision_id=$r AND a.sha256=$sha;
                """, ("$p", project), ("$r", latest!.Id), ("$sha", metadata.Sha256)) is not null;
            return row with { Wave = metadata, Audio = knownTake ? ImportAudio.Unchanged : ImportAudio.New };
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return row with { Problem = ImportProblem.MissingWave };
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            return row with { Problem = ImportProblem.InvalidWave };
        }
    }

    private static Mapping Locate(SqliteConnection db, Guid project, ScriptKey key)
    {
        using var command = Command(db, """
            SELECT d.character_id,r.id,r.revision_no,r.text,r.status,r.direction
            FROM dialogs d
            LEFT JOIN variants v ON v.project_id=d.project_id AND v.dialog_id=d.id AND v.variant_key=$v
            LEFT JOIN languages l ON l.project_id=d.project_id AND l.tag=$l
            LEFT JOIN translations x ON x.project_id=v.project_id AND x.variant_id=v.id AND x.language_id=l.id
            LEFT JOIN revisions r ON r.project_id=x.project_id AND r.translation_id=x.id
            WHERE d.project_id=$p AND d.game_key=$k ORDER BY r.revision_no DESC LIMIT 1;
            """, ("$p", project), ("$k", key.GameKey), ("$v", key.Variant), ("$l", key.Language));
        using var reader = command.ExecuteReader();
        return reader.Read() ? new(reader.GetGuid(0), reader.IsDBNull(1) ? null : ReadRevision(reader, 1)) : new(null, null);
    }

    private static Guid? GetProfileVersion(SqliteConnection db, Guid project, Guid character) =>
        Scalar(db, """
            SELECT v.id FROM character_details c JOIN profile_versions v
            ON v.project_id=c.project_id AND v.profile_id=c.profile_id
            WHERE c.project_id=$p AND c.character_id=$c ORDER BY v.rowid DESC LIMIT 1;
            """, ("$p", project), ("$c", character)) is string id ? Guid.Parse(id) : null;

    private static Guid SaveRevision(SqliteConnection db, Guid project, Guid character, ImportRow row)
    {
        if (row.Text == ImportText.Unchanged) return row.RevisionId!.Value;
        var source = row.Source;
        var prior = row.RevisionId is { } id ? ReadDialogRevision(db, project, id) : null;
        var direction = prior is null ? new Direction(source.Direction) : prior.Direction with { Notes = source.Direction };
        if (prior?.Script.Text != source.Text)
            direction = direction with { Emphasis = "", PauseAfter = 0, PauseMilliseconds = 0 };
        var snapshot = AppendScriptSnapshot(db, project, character, source);
        var language = DialogLanguage(db, project, source.Key.Language);
        var lexicon = ReadLexicon(db, project, language);
        RecordDialogParts(db, project, snapshot, language, source, direction, lexicon.Version, prior);
        return snapshot;
    }

    private static Guid AppendScriptSnapshot(SqliteConnection db, Guid project, Guid character, ManifestRow source)
    {
        var key = source.Key;
        var id = Guid.NewGuid();
        Execute(db, """
            INSERT INTO dialogs(id,project_id,character_id,game_key) VALUES($d,$p,$c,$k)
                ON CONFLICT(project_id,game_key) DO NOTHING;
            INSERT INTO languages(id,project_id,tag) VALUES($lang,$p,$l)
                ON CONFLICT(project_id,tag) DO NOTHING;
            INSERT INTO variants(id,project_id,dialog_id,variant_key)
                SELECT $variant,$p,id,$v FROM dialogs WHERE project_id=$p AND game_key=$k
                ON CONFLICT(project_id,dialog_id,variant_key) DO NOTHING;
            INSERT INTO translations(id,project_id,variant_id,language_id)
                SELECT $translation,$p,v.id,l.id FROM variants v
                JOIN dialogs d ON d.project_id=v.project_id AND d.id=v.dialog_id
                JOIN languages l ON l.project_id=v.project_id AND l.tag=$l
                WHERE d.project_id=$p AND d.game_key=$k AND v.variant_key=$v
                ON CONFLICT(project_id,variant_id,language_id) DO NOTHING;
            INSERT INTO revisions(id,project_id,translation_id,revision_no,text,status,direction)
                SELECT $id,$p,x.id,1+coalesce((SELECT max(revision_no) FROM revisions
                    WHERE project_id=$p AND translation_id=x.id),0),$text,$status,$direction
                FROM translations x JOIN variants v ON v.project_id=x.project_id AND v.id=x.variant_id
                JOIN dialogs d ON d.project_id=v.project_id AND d.id=v.dialog_id
                JOIN languages l ON l.project_id=x.project_id AND l.id=x.language_id
                WHERE d.project_id=$p AND d.game_key=$k AND v.variant_key=$v AND l.tag=$l;
            """, ("$id", id), ("$p", project), ("$c", character), ("$k", key.GameKey),
            ("$v", key.Variant), ("$l", key.Language), ("$d", Guid.NewGuid()), ("$lang", Guid.NewGuid()),
            ("$variant", Guid.NewGuid()), ("$translation", Guid.NewGuid()),
            ("$text", source.Text), ("$status", source.Status), ("$direction", source.Direction));
        return id;
    }

    private static void SaveTake(SqliteConnection db, Guid project, Guid revision, Guid? profileVersion,
        Guid session, WaveMetadata wave)
    {
        Execute(db, """
            INSERT INTO wave_originals(project_id,sha256,sample_rate,channels,bit_depth,frames,bytes)
                VALUES($p,$sha,$rate,$channels,$bits,$frames,$bytes) ON CONFLICT(project_id,sha256) DO NOTHING;
            INSERT INTO takes(id,project_id,revision_id,profile_version_id,origin,take_no,recorded_utc,session_id)
                VALUES($take,$p,$r,$v,'local',1+coalesce((SELECT max(take_no) FROM takes
                    WHERE project_id=$p AND revision_id=$r),0),$utc,$session);
            INSERT INTO take_originals(project_id,take_id,sha256) VALUES($p,$take,$sha);
            """, ("$p", project), ("$sha", wave.Sha256), ("$rate", wave.SampleRate), ("$channels", wave.Channels),
            ("$bits", wave.BitDepth), ("$frames", wave.Frames), ("$bytes", wave.Bytes), ("$take", Guid.NewGuid()),
            ("$r", revision), ("$v", profileVersion), ("$utc", DateTimeOffset.UtcNow.ToString("O")), ("$session", session));
    }

    private static string ResolveSource(string folder, string relative)
    {
        string[] parts = relative.Split(['/', '\\']);
        if (parts.Any(part => part is "" or "." or ".." || part.Contains(':')))
            throw new InvalidDataException("WAV must be relative to the manifest folder.");

        string path = folder;
        foreach (string part in parts)
        {
            path = Path.Combine(path, part);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("WAV path contains a symbolic link.");
        }
        return path;
    }

    private static void SaveOriginal(string originals, string sourceFolder, string relative, WaveMetadata expected,
        List<string> created, CancellationToken cancellation)
    {
        string final = OriginalPath(originals, expected.Sha256);
        if (File.Exists(final))
        {
            if (CheckOriginal(final, expected, token: cancellation) != MediaState.Verified)
                throw new ImportException(ImportProblem.DamagedOriginal);
            return;
        }

        string temporary = Path.Combine(originals, $".import-{Guid.NewGuid():N}.tmp");
        try
        {
            using var source = File.OpenRead(ResolveSource(sourceFolder, relative));
            using (var staging = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                if (source.Length != expected.Bytes) throw new ImportException(ImportProblem.StalePreview);
                var buffer = new byte[81920];
                for (long remaining = expected.Bytes; remaining > 0;)
                {
                    cancellation.ThrowIfCancellationRequested();
                    int count = (int)Math.Min(remaining, buffer.Length);
                    source.ReadExactly(buffer.AsSpan(0, count));
                    staging.Write(buffer.AsSpan(0, count));
                    remaining -= count;
                }
                if (source.ReadByte() != -1) throw new ImportException(ImportProblem.StalePreview);
                staging.Flush(true);
                staging.Position = 0;
                if (WaveReader.Inspect(staging, cancellation) != expected)
                    throw new ImportException(ImportProblem.StalePreview);
            }
            File.Move(temporary, final);
            created.Add(final);
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The library reports any staged or unreferenced file on reopening.
        }
    }
}
