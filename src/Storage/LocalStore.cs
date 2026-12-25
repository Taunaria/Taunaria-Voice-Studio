using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using TVS.Application;
using TVS.Core;

[assembly: InternalsVisibleTo("TVS.Tests")]

namespace TVS.Storage;

public sealed partial class LocalStore : IProjectStore, IAudioAnalysisCache
{
    private readonly string root;

    public LocalStore() : this(DefaultRoot()) { }

    private static string DefaultRoot()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.Create);
        if (!Path.IsPathFullyQualified(local)) throw new IOException("Missing local profile.");
        return Path.Combine(local, "Taunaria", "VoiceStudio");
    }

    internal LocalStore(string directory)
    {
        root = Path.GetFullPath(directory);
        PrivateDirectory(root);
    }

    private static void PrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public string? UiLanguage
    {
        get
        {
            string file = Path.Combine(root, "ui-language");
            var tag = File.Exists(file) ? File.ReadAllText(file) : null;
            return tag is "de" or "en" ? tag : null;
        }
        set
        {
            string temp = Path.Combine(root, Path.GetRandomFileName());
            File.WriteAllText(temp, value);
            File.Move(temp, Path.Combine(root, "ui-language"), true);
        }
    }

    public IEnumerable<Guid> ProjectIds()
    {
        foreach (var path in Directory.EnumerateDirectories(root))
            if (Guid.TryParseExact(Path.GetFileName(path), "D", out var id)) yield return id;
    }

    public Project Create(string name)
    {
        var id = Guid.NewGuid();
        string staging = Path.Combine(root, $".creating-{id}");
        PrivateDirectory(staging);
        PrivateDirectory(Path.Combine(staging, "originals"));
        PrivateDirectory(Path.Combine(staging, "cache"));
        var result = Access(staging, id, true, db =>
        {
            Execute(db, "INSERT INTO projects(id,name) VALUES($id,$name)", ("$id", id), ("$name", name));
            Guid de = Guid.NewGuid();
            Execute(db, """
                INSERT INTO languages(id,project_id,tag) VALUES($de,$p,'de'),($en,$p,'en');
                INSERT INTO workspace(project_id,language_id) VALUES($p,$de);
                """, ("$p", id), ("$de", de), ("$en", Guid.NewGuid()));
        });
        Directory.Move(staging, Folder(id));
        return result;
    }

    public Project Load(Guid id) => Access(Folder(id), id, false, null);

    public Project AddCharacter(Guid projectId, string name) =>
        Access(Folder(projectId), projectId, false, db =>
            Execute(db, """
                INSERT INTO characters(id,project_id,name) VALUES($id,$p,$name);
                UPDATE workspace SET character_id=$id WHERE project_id=$p;
                """, ("$id", Guid.NewGuid()), ("$p", projectId), ("$name", name)));

    public Project Remember(Guid projectId, Guid? characterId, Guid languageId) =>
        Access(Folder(projectId), projectId, false, db =>
            Execute(db, "UPDATE workspace SET character_id=$c,language_id=$l WHERE project_id=$p",
                ("$c", characterId), ("$l", languageId), ("$p", projectId)));

    private string Folder(Guid id) => Path.Combine(root, id.ToString());

    private static Project Access(string folder, Guid id, bool create, Action<SqliteConnection>? change) =>
        Access(folder, id, create, change is not null, (db, _) =>
        {
            change?.Invoke(db);
            return Read(db, id);
        });

    private static T Access<T>(string folder, Guid id, bool create, bool write,
        Func<SqliteConnection, SqliteTransaction, T> operation)
    {
        try
        {
            // Serialize migration, backup and use across simultaneous studio instances.
            using var guard = File.Open(Path.Combine(folder, ".lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.None);
            using var db = Schema.Open(Path.Combine(folder, "studio.sqlite"), create);
            Schema.Apply(db, create, Schema.Versions);
            using var transaction = db.BeginTransaction(deferred: !write);
            if (!create && Scalar(db, "SELECT id FROM projects WHERE id=$p", ("$p", id)) is null)
                throw new InvalidDataException("Project identity mismatch.");
            var result = operation(db, transaction);
            transaction.Commit();
            return result;
        }
        catch (Exception ex) when (ex is SqliteException or FormatException or InvalidCastException)
        {
            throw new InvalidDataException("Cannot read or update project.", ex);
        }
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, params (string Name, object? Value)[] values)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values)
            command.Parameters.AddWithValue(name, value is Guid guid ? guid.ToString() : value ?? DBNull.Value);
        return command;
    }

    private static void Execute(SqliteConnection db, string sql, params (string Name, object? Value)[] values)
    {
        using var command = Command(db, sql, values);
        command.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection db, string sql, params (string Name, object? Value)[] values)
    {
        using var command = Command(db, sql, values);
        return command.ExecuteScalar();
    }

    private static Project Read(SqliteConnection db, Guid id)
    {
        using var command = db.CreateCommand();
        command.Parameters.AddWithValue("$p", id.ToString());
        command.CommandText = """
            SELECT name,character_id,language_id,(SELECT count(*) FROM dialogs WHERE project_id=$p)
            FROM projects JOIN workspace ON id=project_id WHERE id=$p;
            SELECT id,name FROM characters WHERE project_id=$p ORDER BY name,id;
            SELECT id,tag FROM languages WHERE project_id=$p ORDER BY tag;
            """;
        using var rows = command.ExecuteReader();
        if (!rows.Read()) throw new InvalidDataException("Project identity mismatch.");
        string name = rows.GetString(0);
        Guid? character = rows.IsDBNull(1) ? null : rows.GetGuid(1);
        Guid language = rows.GetGuid(2);
        int count = rows.GetInt32(3);
        List<Character> characters = [];
        rows.NextResult();
        while (rows.Read()) characters.Add(new(rows.GetGuid(0), rows.GetString(1)));
        List<Language> languages = [];
        rows.NextResult();
        while (rows.Read()) languages.Add(new(rows.GetGuid(0), rows.GetString(1)));
        if (!languages.Any(l => l.Id == language) ||
            (character.HasValue && !characters.Any(c => c.Id == character)))
            throw new InvalidDataException("Invalid workspace.");
        return new(id, name, [.. characters], [.. languages], character, language, count);
    }
}
