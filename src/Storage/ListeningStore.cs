using System.Text.Json;
using Microsoft.Data.Sqlite;
using TVS.Core;

namespace TVS.Storage;

public sealed partial class LocalStore
{
    public Stream OpenOriginal(Guid project, string hash)
    {
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit)) throw new InvalidDataException();
        return File.OpenRead(OriginalPath(Originals(project), hash));
    }

    public PairHistory[] History(Guid project, Guid character, Guid language) =>
        Access<PairHistory[]>(Folder(project), project, false, false, (db, _) =>
        {
            using var command = Command(db, """
                SELECT s.revision_id,s.first_take,s.second_take,
                    json_extract(s.state,'$.Left.Answer') IS NOT NULL AND json_extract(s.state,'$.Right.Answer') IS NOT NULL
                FROM listening_sessions s
                JOIN revisions r ON r.id=s.revision_id JOIN translations x ON x.id=r.translation_id
                JOIN variants v ON v.id=x.variant_id JOIN dialogs d ON d.id=v.dialog_id
                WHERE s.project_id=$p AND d.character_id=$c AND x.language_id=$l
                ORDER BY s.touched DESC
                """, ("$p", project), ("$c", character), ("$l", language));
            using var row = command.ExecuteReader();
            var history = new List<PairHistory>();
            while (row.Read())
                history.Add(new(new(row.GetGuid(0), row.GetInt32(1), row.GetInt32(2)), row.GetBoolean(3)));
            return [.. history];
        });

    public ListeningSession OpenPair(Guid project, TakePair pair, bool reverse) =>
        Access(Folder(project), project, false, true, (db, _) =>
        {
            var id = Guid.NewGuid();
            var initial = new ListeningSession(id, new(reverse ? pair.Second : pair.First),
                new(reverse ? pair.First : pair.Second));
            using var command = Command(db, """
                INSERT INTO listening_sessions(id,project_id,revision_id,first_take,second_take,state,touched)
                VALUES($id,$p,$r,$a,$b,$state,(SELECT coalesce(max(touched),0)+1 FROM listening_sessions))
                ON CONFLICT(project_id,revision_id,first_take,second_take) DO UPDATE SET touched=excluded.touched
                RETURNING state
                """, ("$id", id), ("$p", project), ("$r", pair.Revision), ("$a", pair.First),
                ("$b", pair.Second), ("$state", JsonSerializer.Serialize(initial)));
            return DecodeSession(command.ExecuteScalar());
        });

    private static ListeningSession DecodeSession(object? value)
    {
        try
        {
            return value is string json && JsonSerializer.Deserialize<ListeningSession>(json) is { } session
                ? session : throw new InvalidDataException();
        }
        catch (JsonException ex) { throw new InvalidDataException("Invalid listening session.", ex); }
    }

    private static ListeningSession LoadSession(SqliteConnection db, Guid project, Guid id) =>
        DecodeSession(Scalar(db, "SELECT state FROM listening_sessions WHERE project_id=$p AND id=$id",
            ("$p", project), ("$id", id)));

    public ListeningSession ChangeReview(Guid project, Guid session, int version, ReviewChange change) =>
        Access(Folder(project), project, false, true, (db, _) =>
        {
            var current = LoadSession(db, project, session);
            if (current.Version != version) throw new InvalidDataException("Stale listening session.");
            var next = current.Apply(change);
            Execute(db, """
                UPDATE listening_sessions SET state=$state,touched=(SELECT max(touched)+1 FROM listening_sessions)
                WHERE project_id=$p AND id=$id
                """, ("$state", JsonSerializer.Serialize(next)), ("$p", project), ("$id", session));
            return next;
        });

    public TakeSource[] Reveal(Guid project, Guid session) =>
        Access(Folder(project), project, false, false, (db, _) =>
        {
            var state = LoadSession(db, project, session);
            if (!state.Completed) throw new InvalidDataException();
            using var command = Command(db, """
                SELECT t.take_no,t.origin,p.name FROM listening_sessions s
                JOIN takes t ON t.project_id=s.project_id AND t.revision_id=s.revision_id
                LEFT JOIN profile_versions v ON v.id=t.profile_version_id
                LEFT JOIN voice_profiles p ON p.id=v.profile_id
                WHERE s.project_id=$p AND s.id=$id AND t.take_no IN (s.first_take,s.second_take)
                """, ("$p", project), ("$id", session));
            using var rows = command.ExecuteReader();
            var sources = new List<TakeSource>();
            while (rows.Read())
                sources.Add(new(rows.GetInt32(0), rows.GetString(1), rows.IsDBNull(2) ? null : rows.GetString(2)));
            return sources.OrderBy(s => s.Take == state.Left.Take ? 0 : 1).ToArray();
        });
}
