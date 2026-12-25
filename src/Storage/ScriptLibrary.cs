using Microsoft.Data.Sqlite;
using TVS.Application;
using TVS.Core;

namespace TVS.Storage;

public sealed partial class LocalStore
{
    public ScriptLibrary ReadScripts(Guid projectId, bool verifyMedia, CancellationToken token) =>
        Access(Folder(projectId), projectId, false, false, (db, _) =>
        {
            var entries = new List<ScriptEntry>();
            var takes = new Dictionary<Guid, List<OriginalTake>>();
            var checkedMedia = new Dictionary<WaveMetadata, MediaState>();
            string originals = Originals(projectId);
            using var command = Command(db, """
                SELECT t.revision_id,t.take_no,o.sha256,o.sample_rate,o.channels,o.bit_depth,o.frames,o.bytes
                FROM takes t JOIN take_originals a ON a.project_id=t.project_id AND a.take_id=t.id
                JOIN wave_originals o ON o.project_id=a.project_id AND o.sha256=a.sha256
                WHERE t.project_id=$p ORDER BY t.take_no;

                SELECT d.character_id,d.game_key,coalesce(v.variant_key,'default'),l.tag,
                    r.id,r.revision_no,r.text,r.status,r.direction
                FROM dialogs d JOIN variants v ON v.project_id=d.project_id AND v.dialog_id=d.id
                JOIN translations x ON x.project_id=v.project_id AND x.variant_id=v.id
                JOIN languages l ON l.project_id=x.project_id AND l.id=x.language_id
                JOIN revisions r ON r.project_id=x.project_id AND r.translation_id=x.id
                WHERE d.project_id=$p ORDER BY d.game_key,v.variant_key,l.tag,r.revision_no DESC;

                SELECT sha256 FROM wave_originals WHERE project_id=$p;
                """, ("$p", projectId));
            using var rows = command.ExecuteReader();
            while (rows.Read())
            {
                token.ThrowIfCancellationRequested();
                var revision = rows.GetGuid(0);
                if (!takes.TryGetValue(revision, out var clips)) takes[revision] = clips = [];
                var wave = ReadMetadata(rows, 2);
                if (!checkedMedia.TryGetValue(wave, out var state))
                    checkedMedia[wave] = state = CheckOriginal(OriginalPath(originals, wave.Sha256), wave, verifyMedia, token);
                clips.Add(new(rows.GetInt32(1), wave, state));
            }
            rows.NextResult();
            while (rows.Read())
            {
                var revision = ReadRevision(rows, 4);
                entries.Add(new(rows.GetGuid(0), new(rows.GetString(1), rows.GetString(2), rows.GetString(3)),
                    revision, takes.TryGetValue(revision.Id, out var clips) ? [.. clips] : []));
            }
            rows.NextResult();
            var tracked = new HashSet<string>(StringComparer.Ordinal);
            while (rows.Read()) tracked.Add(rows.GetString(0) + ".wav");
            int untracked = Directory.Exists(originals)
                ? Directory.EnumerateFiles(originals).Count(file => !tracked.Contains(Path.GetFileName(file))) : 0;
            return new ScriptLibrary([.. entries], untracked);
        });

    private string Originals(Guid project) => Path.Combine(Folder(project), "originals");
    private static string OriginalPath(string folder, string sha256) => Path.Combine(folder, sha256 + ".wav");
    private static ScriptVersion ReadRevision(SqliteDataReader row, int i) =>
        new(row.GetGuid(i), row.GetInt32(i + 1), row.GetString(i + 2), row.GetString(i + 3), row.GetString(i + 4));

    private static WaveMetadata ReadMetadata(SqliteDataReader row, int i) =>
        new(row.GetString(i), row.GetInt32(i + 1), row.GetInt32(i + 2), row.GetInt32(i + 3),
            row.GetInt32(i + 4), row.GetInt64(i + 5));

    private static MediaState CheckOriginal(string path, WaveMetadata expected, bool verify = true,
        CancellationToken token = default)
    {
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length != expected.Bytes ||
                (verify && WaveReader.Inspect(input, token) != expected)) return MediaState.Damaged;
            return verify ? MediaState.Verified : MediaState.Unchecked;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return MediaState.Missing;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return MediaState.Damaged;
        }
    }
}
