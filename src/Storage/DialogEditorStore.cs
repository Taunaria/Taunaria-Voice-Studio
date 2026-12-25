using System.Text.Json;
using Microsoft.Data.Sqlite;
using TVS.Application;
using TVS.Core;

namespace TVS.Storage;

public sealed partial class LocalStore
{
    private const string DialogProjection = """
        SELECT r.id,r.revision_no,r.text,r.status,r.direction,
            coalesce(e.text_id,r.id),coalesce(e.direction_id,r.id),d.details,
            coalesce(e.lexicon_version,0),p.entries,e.revision_id IS NOT NULL
        FROM revisions r JOIN translations x ON x.project_id=r.project_id AND x.id=r.translation_id
        LEFT JOIN editor_revisions e ON e.project_id=r.project_id AND e.revision_id=r.id
        LEFT JOIN direction_details d ON d.project_id=e.project_id AND d.revision_id=e.direction_id
        LEFT JOIN pronunciation_versions p ON p.project_id=e.project_id AND p.language_id=e.language_id
            AND p.version=e.lexicon_version
        """;

    public DialogEditorState ReadDialog(Guid project, Guid character, ScriptKey key) =>
        Access(Folder(project), project, false, false, (db, _) => LoadDialogEditor(db, project, character, key));

    public DialogEditorState SaveDialog(Guid project, Guid character, ScriptKey key, Guid? expectedRevision,
        int expectedLexicon, DialogDraft draft)
    {
        DialogEditing.Validate(draft);
        return Access(Folder(project), project, false, true, (db, _) =>
        {
            var state = LoadDialogEditor(db, project, character, key);
            var prior = state.Current;
            if (prior?.Script.Id != expectedRevision || state.LatestLexicon.Version != expectedLexicon)
                throw new InvalidDataException("Stale dialog or pronunciation version.");

            var language = DialogLanguage(db, project, key.Language);
            var lexicon = prior?.Lexicon ?? state.LatestLexicon;
            if (!lexicon.Entries.SequenceEqual(draft.Pronunciations))
            {
                lexicon = SaveLanguageLexicon(db, project, language, key, prior?.Script.Id,
                    state.LatestLexicon, draft.Pronunciations);
            }
            if (prior is not null && prior.Script.Text == draft.Text && prior.Direction == draft.Direction &&
                prior.Lexicon.Version == lexicon.Version) return state;

            var status = prior?.Script.Text == draft.Text ? prior.Script.Status : "draft";
            var source = new ManifestRow(key, draft.Text, status, draft.Direction.Notes, null);
            var id = AppendScriptSnapshot(db, project, character, source);
            RecordDialogParts(db, project, id, language, source, draft.Direction, lexicon.Version, prior);
            return LoadDialogEditor(db, project, character, key);
        });
    }

    public DialogEditorState RestoreDialog(Guid project, Guid character, ScriptKey key, Guid expectedRevision, Guid restore) =>
        Access(Folder(project), project, false, true, (db, _) =>
        {
            var state = LoadDialogEditor(db, project, character, key);
            if (state.Current?.Script.Id != expectedRevision) throw new InvalidDataException("Stale dialog.");
            var historical = state.History.FirstOrDefault(r => r.Script.Id == restore)
                ?? throw new InvalidDataException("Unknown dialog revision.");
            if (historical.Script.Id == expectedRevision) return state;

            var language = DialogLanguage(db, project, key.Language);
            var source = new ManifestRow(key, historical.Script.Text, historical.Script.Status,
                historical.Direction.Notes, null);
            var id = AppendScriptSnapshot(db, project, character, source);
            RecordDialogParts(db, project, id, language, source, historical.Direction,
                historical.Lexicon.Version, historical);
            return LoadDialogEditor(db, project, character, key);
        });

    private static Guid DialogLanguage(SqliteConnection db, Guid project, string tag) =>
        Scalar(db, "SELECT id FROM languages WHERE project_id=$p AND tag=$tag", ("$p", project), ("$tag", tag))
            is string id ? Guid.Parse(id) : throw new InvalidDataException("Unknown dialog language.");

    private static DialogEditorState LoadDialogEditor(SqliteConnection db, Guid project, Guid character, ScriptKey key)
    {
        if (Scalar(db, """
            SELECT 1 FROM dialogs d JOIN variants v ON v.project_id=d.project_id AND v.dialog_id=d.id
            WHERE d.project_id=$p AND d.character_id=$c AND d.game_key=$k AND v.variant_key=$v
            """, ("$p", project), ("$c", character), ("$k", key.GameKey), ("$v", key.Variant)) is null)
            throw new InvalidDataException("Unknown dialog variant.");

        var language = DialogLanguage(db, project, key.Language);
        var lexicon = ReadLexicon(db, project, language);
        using var command = Command(db, DialogProjection + "\n" + """
            JOIN variants v ON v.project_id=x.project_id AND v.id=x.variant_id
            JOIN dialogs g ON g.project_id=v.project_id AND g.id=v.dialog_id
            WHERE r.project_id=$p AND g.character_id=$c AND g.game_key=$k AND v.variant_key=$v AND x.language_id=$l
            ORDER BY r.revision_no DESC
            """, ("$p", project), ("$c", character), ("$k", key.GameKey), ("$v", key.Variant), ("$l", language));
        var revisions = new List<DialogRevision>();
        using var rows = command.ExecuteReader();
        while (rows.Read()) revisions.Add(ReadEditorRevision(rows));
        return new([.. revisions], lexicon);
    }

    private static DialogRevision ReadDialogRevision(SqliteConnection db, Guid project, Guid revision)
    {
        using var command = Command(db, DialogProjection + " WHERE r.project_id=$p AND r.id=$r",
            ("$p", project), ("$r", revision));
        using var row = command.ExecuteReader();
        return row.Read() ? ReadEditorRevision(row) : throw new InvalidDataException("Unknown dialog revision.");
    }

    private static DialogRevision ReadEditorRevision(SqliteDataReader row)
    {
        var script = ReadRevision(row, 0);
        return new(script, row.GetGuid(5), row.GetGuid(6),
            row.IsDBNull(7) ? new(script.Direction) : DecodeEditor<Direction>(row.GetString(7)),
            new(row.GetInt32(8), row.IsDBNull(9) ? [] : DecodeEditor<Pronunciation[]>(row.GetString(9))),
            row.GetBoolean(10));
    }

    private static T DecodeEditor<T>(string value)
    {
        try { return Decode<T>(value); }
        catch (JsonException ex) { throw new InvalidDataException("Invalid editor data.", ex); }
    }

    private static Lexicon ReadLexicon(SqliteConnection db, Guid project, Guid language)
    {
        using var command = Command(db, """
            SELECT version,entries FROM pronunciation_versions
            WHERE project_id=$p AND language_id=$l ORDER BY version DESC LIMIT 1
            """, ("$p", project), ("$l", language));
        using var row = command.ExecuteReader();
        return row.Read() ? new(row.GetInt32(0), DecodeEditor<Pronunciation[]>(row.GetString(1))) : new(0, []);
    }

    private static Lexicon SaveLanguageLexicon(SqliteConnection db, Guid project, Guid language, ScriptKey editing,
        Guid? editingRevision, Lexicon latest, Pronunciation[] entries)
    {
        if (latest.Entries.SequenceEqual(entries)) return latest;
        var next = new Lexicon(checked(latest.Version + 1), entries);
        Execute(db, """
            INSERT INTO pronunciation_versions(project_id,language_id,version,entries) VALUES($p,$l,$n,$data)
            """, ("$p", project), ("$l", language), ("$n", next.Version), ("$data", JsonSerializer.Serialize(entries)));
        var affected = new List<(Guid Character, ScriptKey Key, Guid Revision)>();
        using (var command = Command(db, """
            SELECT g.character_id,g.game_key,v.variant_key,r.id
            FROM translations x JOIN variants v ON v.project_id=x.project_id AND v.id=x.variant_id
            JOIN dialogs g ON g.project_id=v.project_id AND g.id=v.dialog_id
            JOIN revisions r ON r.project_id=x.project_id AND r.translation_id=x.id
            WHERE x.project_id=$p AND x.language_id=$l AND r.revision_no=(
                SELECT max(revision_no) FROM revisions WHERE project_id=x.project_id AND translation_id=x.id)
            """, ("$p", project), ("$l", language)))
        using (var rows = command.ExecuteReader())
            while (rows.Read())
            {
                var revision = rows.GetGuid(3);
                if (revision != editingRevision)
                    affected.Add((rows.GetGuid(0), new(rows.GetString(1), rows.GetString(2), editing.Language), revision));
            }

        foreach (var item in affected)
        {
            var prior = ReadDialogRevision(db, project, item.Revision);
            var source = new ManifestRow(item.Key, prior.Script.Text, prior.Script.Status, prior.Direction.Notes, null);
            var revision = AppendScriptSnapshot(db, project, item.Character, source);
            RecordDialogParts(db, project, revision, language, source, prior.Direction, next.Version, prior);
        }
        return next;
    }

    private static void RecordDialogParts(SqliteConnection db, Guid project, Guid revision, Guid language,
        ManifestRow source, Direction direction, int lexiconVersion, DialogRevision? prior)
    {
        var textId = prior is not null && (prior.Script.Text, prior.Script.Status) == (source.Text, source.Status)
            ? prior.TextId : revision;
        var directionId = prior?.Direction == direction ? prior.DirectionId : revision;
        Execute(db, """
            INSERT INTO direction_details(project_id,revision_id,details) VALUES($p,$d,$details)
                ON CONFLICT(project_id,revision_id) DO NOTHING;
            INSERT INTO editor_revisions(project_id,revision_id,text_id,direction_id,language_id,lexicon_version)
                VALUES($p,$r,$t,$d,$l,$lex)
            """, ("$p", project), ("$r", revision), ("$t", textId), ("$d", directionId), ("$l", language),
            ("$details", JsonSerializer.Serialize(direction)), ("$lex", lexiconVersion == 0 ? null : lexiconVersion));
    }
}
