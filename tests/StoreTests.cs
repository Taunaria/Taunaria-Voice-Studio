using Microsoft.Data.Sqlite;
using TVS.Application;
using TVS.Storage;
using Xunit;

namespace TVS.Tests;

public sealed class StoreTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("tvs-").FullName;
    public void Dispose() => Directory.Delete(root, true);
    private Studio Restart() => new(new LocalStore(root));
    private string Database(Guid id) => Path.Combine(root, id.ToString(), "studio.sqlite");

    [Fact]
    public void RestartPreservesSeparateCastAndScriptLanguages()
    {
        var studio = Restart();
        studio.UiLanguage = "en";
        var a = studio.AddCharacter(studio.Create("First").Id, "Lee");
        var b = studio.AddCharacter(studio.Create("Second").Id, "Lee");
        Assert.NotEqual(a.LastCharacter, b.LastCharacter);
        var english = a.Languages.Single(l => l.Tag == "en");
        studio.Select(a.Id, a.LastCharacter, english.Id);
        studio.UiLanguage = "de";

        var reopened = Restart();
        Assert.Equal("de", reopened.UiLanguage);
        Assert.Equal(2, reopened.Browse().Projects.Length);
        Assert.Throws<InvalidDataException>(() => reopened.Select(a.Id, b.LastCharacter, english.Id));
        Assert.Throws<InvalidDataException>(() => reopened.Select(b.Id, b.LastCharacter, english.Id));
        Assert.Equal(english.Id, reopened.Resume(a.Id).LastLanguage);
        Assert.Equal(b.LastLanguage, reopened.Resume(b.Id).LastLanguage);
        Assert.Equal(a.LastCharacter, Assert.Single(reopened.Resume(a.Id).Characters).Id);
        Assert.Equal(b.LastCharacter, Assert.Single(reopened.Resume(b.Id).Characters).Id);
        Assert.True(Directory.Exists(Path.Combine(root, a.Id.ToString(), "originals")));
        Assert.True(Directory.Exists(Path.Combine(root, a.Id.ToString(), "cache")));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute,
                File.GetUnixFileMode(Path.GetDirectoryName(Database(a.Id))!));
    }

    [Theory]
    [InlineData("  ")]
    [InlineData("name\nline")]
    public void RejectsInvalidNameBeforeCreation(string name)
    {
        Assert.Throws<ArgumentException>(() => Restart().Create(name));
        Assert.Empty(Directory.GetDirectories(root));
    }

    [Fact]
    public void ResumeUsesTheSelectedCharacterInsteadOfTheLastCreatedOne()
    {
        var studio = Restart();
        var first = studio.AddCharacter(studio.Create("Story").Id, "A");
        var second = studio.AddCharacter(first.Id, "B");
        Assert.NotEqual(first.LastCharacter, second.LastCharacter);
        studio.Select(first.Id, first.LastCharacter, first.Languages.Single(l => l.Tag == "en").Id);
        var resumed = Restart().Resume(first.Id);
        Assert.Equal(2, resumed.Characters.Length);
        Assert.Equal(first.LastCharacter, resumed.LastCharacter);
        Assert.Equal("en", resumed.Languages.Single(l => l.Id == resumed.LastLanguage).Tag);
    }

    [Fact]
    public void NamesDoNotControlStoragePaths()
    {
        var project = Restart().Create("../test");
        Assert.True(File.Exists(Database(project.Id)));
        Assert.Equal("../test", Restart().Resume(project.Id).Name);
    }

    [Fact]
    public void IdentityChainIsImmutableAndReferentiallyConstrained()
    {
        var studio = Restart();
        var p = studio.AddCharacter(studio.Create("Test").Id, "Alice");
        using var db = Schema.Open(Database(p.Id));
        Guid dialog = Guid.NewGuid(), variant = Guid.NewGuid(), translation = Guid.NewGuid(),
            revision = Guid.NewGuid(), take = Guid.NewGuid();
        Sql(db, $"""
            INSERT INTO dialogs VALUES('{dialog}','{p.Id}','{p.LastCharacter}','game.dialog.1');
            INSERT INTO variants(id,project_id,dialog_id) VALUES('{variant}','{p.Id}','{dialog}');
            INSERT INTO translations VALUES('{translation}','{p.Id}','{variant}','{p.LastLanguage}');
            INSERT INTO revisions VALUES('{revision}','{p.Id}','{translation}',1,'Text','draft','');
            INSERT INTO takes VALUES('{take}','{p.Id}','{revision}',NULL,'local',NULL,NULL,1,'2026-01-01T00:00:00Z','session');
            """);

        foreach (var table in new[] { "projects", "characters", "dialogs", "variants", "languages",
                     "translations", "revisions", "takes" })
            Reject(db, $"UPDATE {table} SET id='{Guid.NewGuid()}'");
        Reject(db, "UPDATE revisions SET text='changed'");
        Reject(db, "DELETE FROM revisions");
        Reject(db, $"INSERT INTO variants(id,project_id,dialog_id) VALUES('bad','{p.Id}','{dialog}')");
        Reject(db, $"INSERT INTO variants(id,project_id,dialog_id) VALUES('{Guid.Empty}','{p.Id}','{dialog}')");
        Reject(db, $"INSERT INTO variants(id,project_id,dialog_id) VALUES('{variant}','{p.Id}','{dialog}')");
        Reject(db, $"INSERT INTO variants(id,project_id,dialog_id) VALUES('{Guid.NewGuid()}','{p.Id}','{Guid.NewGuid()}')");
        Reject(db, $"INSERT INTO languages VALUES('{Guid.NewGuid()}','{p.Id}','DE')");
        Reject(db, $"INSERT INTO projects(id,name) VALUES('{Guid.NewGuid()}','Other')");
        Assert.Equal(take.ToString(), Sql(db, "SELECT id FROM takes"));
    }

    [Fact]
    public void BrokenMigrationRollsBackAllStepsAndLeavesReadableBackup()
    {
        string path = Path.Combine(root, "upgrade.sqlite");
        using var db = Schema.Open(path, true);
        Schema.Apply(db, true, Schema.Versions[0]);
        Sql(db, $"INSERT INTO projects(id,name) VALUES('{Guid.NewGuid()}','Keep')");
        Assert.Throws<SqliteException>(() => Schema.Apply(db, false, [.. Schema.Versions, "INVALID SQL"]));
        Assert.Equal(1L, Sql(db, "PRAGMA user_version"));
        Assert.Null(Sql(db, "SELECT name FROM sqlite_master WHERE name='dialogs'"));
        Assert.Equal("Keep", Sql(db, "SELECT name FROM projects"));
        using (var backup = Schema.Open(Assert.Single(Directory.GetFiles(root, "*.bak"))))
        {
            Assert.Equal("ok", Sql(backup, "PRAGMA integrity_check"));
            Assert.Equal(1L, Sql(backup, "PRAGMA user_version"));
            Assert.Equal("Keep", Sql(backup, "SELECT name FROM projects"));
        }
        Schema.Apply(db, false, Schema.Versions);
        Schema.Apply(db, false, Schema.Versions);
        Assert.Equal((long)Schema.Versions.Length, Sql(db, "PRAGMA user_version"));
        Assert.Equal(2, Directory.GetFiles(root, "*.bak").Length);
        Assert.Equal("Keep", Sql(db, "SELECT name FROM projects"));
    }

    [Fact]
    public void FutureAndMissingDatabasesStayUntouchedAndDoNotHideOtherProjects()
    {
        var studio = Restart();
        var valid = studio.Create("Valid");
        var future = studio.Create("Future");
        var missing = studio.Create("Missing");
        File.Delete(Database(missing.Id));
        using (var db = Schema.Open(Database(future.Id))) Sql(db, "PRAGMA user_version=999");
        var (projects, unavailable) = Restart().Browse();
        Assert.Equal(valid.Id, Assert.Single(projects).Id);
        Assert.Contains(future.Id, unavailable);
        Assert.Contains(missing.Id, unavailable);
        Assert.False(File.Exists(Database(missing.Id)));
        using var check = Schema.Open(Database(future.Id));
        Assert.Equal(999L, Sql(check, "PRAGMA user_version"));
    }

    private static void Reject(SqliteConnection db, string sql) =>
        Assert.Equal(19, Assert.Throws<SqliteException>(() => Sql(db, sql)).SqliteErrorCode);

    private static object? Sql(SqliteConnection db, string sql)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
