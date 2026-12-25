using Microsoft.Data.Sqlite;

namespace TVS.Storage;

internal static class Schema
{
    // One project per file. Every child has a composite FK back to its own project's parent.
    private const string Identity = """
        id TEXT PRIMARY KEY NOT NULL CHECK(
            length(id)=36 AND id=lower(id) AND id <> '00000000-0000-0000-0000-000000000000'
            AND id GLOB '????????-????-????-????-????????????'
            AND length(replace(id,'-',''))=32 AND replace(id,'-','') NOT GLOB '*[^0-9a-f]*')
        """;

    private static string Entity(string table, string columns) => $"""
        CREATE TABLE {table} (
            {Identity},
            project_id TEXT NOT NULL REFERENCES projects(id),
            {columns},
            UNIQUE(project_id,id)
        ) STRICT;
        CREATE TRIGGER stable_{table} BEFORE UPDATE OF id,project_id ON {table}
            BEGIN SELECT RAISE(ABORT,'immutable identity'); END;
        """;

    internal static readonly string[] Versions =
    [
        $"""
        CREATE TABLE projects (
            {Identity},
            singleton INTEGER NOT NULL UNIQUE DEFAULT 1 CHECK(singleton=1),
            name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND 80)
        ) STRICT;
        CREATE TRIGGER stable_projects BEFORE UPDATE OF id ON projects
            BEGIN SELECT RAISE(ABORT,'immutable identity'); END;
        """ +
        Entity("characters", "name TEXT NOT NULL CHECK(length(trim(name)) BETWEEN 1 AND 80)") +
        Entity("languages", """
            tag TEXT NOT NULL COLLATE NOCASE CHECK(length(trim(tag))>0),
            UNIQUE(project_id,tag)
            """) +
        """
        CREATE TRIGGER stable_tag BEFORE UPDATE OF tag ON languages
            BEGIN SELECT RAISE(ABORT,'immutable language'); END;
        CREATE TABLE workspace (
            project_id TEXT PRIMARY KEY REFERENCES projects(id),
            character_id TEXT,
            language_id TEXT NOT NULL,
            FOREIGN KEY(project_id,character_id) REFERENCES characters(project_id,id),
            FOREIGN KEY(project_id,language_id) REFERENCES languages(project_id,id)
        ) STRICT;
        """,

        Entity("dialogs", """
            character_id TEXT NOT NULL,
            game_key TEXT NOT NULL CHECK(length(trim(game_key))>0),
            UNIQUE(project_id,game_key),
            FOREIGN KEY(project_id,character_id) REFERENCES characters(project_id,id)
            """) +
        Entity("variants", """
            dialog_id TEXT NOT NULL,
            FOREIGN KEY(project_id,dialog_id) REFERENCES dialogs(project_id,id)
            """) +
        Entity("translations", """
            variant_id TEXT NOT NULL,
            language_id TEXT NOT NULL,
            UNIQUE(project_id,variant_id,language_id),
            FOREIGN KEY(project_id,variant_id) REFERENCES variants(project_id,id),
            FOREIGN KEY(project_id,language_id) REFERENCES languages(project_id,id)
            """) +
        Entity("revisions", """
            translation_id TEXT NOT NULL,
            revision_no INTEGER NOT NULL CHECK(revision_no>0),
            text TEXT NOT NULL,
            status TEXT NOT NULL,
            direction TEXT NOT NULL,
            UNIQUE(project_id,translation_id,revision_no),
            FOREIGN KEY(project_id,translation_id) REFERENCES translations(project_id,id)
            """) +
        """
        CREATE TRIGGER immutable_revision BEFORE UPDATE ON revisions
            BEGIN SELECT RAISE(ABORT,'append a revision'); END;
        CREATE TRIGGER retain_revision BEFORE DELETE ON revisions
            BEGIN SELECT RAISE(ABORT,'retain revision'); END;
        """ +
        Entity("voice_profiles", "name TEXT NOT NULL") +
        Entity("profile_versions", """
            profile_id TEXT NOT NULL,
            FOREIGN KEY(project_id,profile_id) REFERENCES voice_profiles(project_id,id)
            """) +
        Entity("takes", """
            revision_id TEXT NOT NULL,
            profile_version_id TEXT,
            origin TEXT NOT NULL,
            model_version TEXT,
            voice_id TEXT,
            take_no INTEGER NOT NULL CHECK(take_no>0),
            recorded_utc TEXT NOT NULL,
            session_id TEXT NOT NULL,
            UNIQUE(project_id,revision_id,take_no),
            FOREIGN KEY(project_id,revision_id) REFERENCES revisions(project_id,id),
            FOREIGN KEY(project_id,profile_version_id) REFERENCES profile_versions(project_id,id)
            """),

        """
        ALTER TABLE variants ADD COLUMN variant_key TEXT;
        UPDATE variants AS v SET variant_key=CASE WHEN id=(
            SELECT min(id) FROM variants WHERE project_id=v.project_id AND dialog_id=v.dialog_id
        ) THEN 'default' ELSE id END;
        CREATE UNIQUE INDEX variant_keys ON variants(project_id,dialog_id,variant_key);

        CREATE TABLE character_details (
            project_id TEXT NOT NULL,
            character_id TEXT NOT NULL,
            profile_id TEXT,
            portrait BLOB CHECK(length(portrait) BETWEEN 1 AND 2097152),
            PRIMARY KEY(project_id,character_id),
            FOREIGN KEY(project_id,character_id) REFERENCES characters(project_id,id),
            FOREIGN KEY(project_id,profile_id) REFERENCES voice_profiles(project_id,id)
        ) STRICT;

        CREATE TABLE wave_originals (
            project_id TEXT NOT NULL REFERENCES projects(id),
            sha256 TEXT NOT NULL CHECK(length(sha256)=64 AND sha256 NOT GLOB '*[^0-9A-F]*'),
            sample_rate INTEGER NOT NULL CHECK(sample_rate BETWEEN 8000 AND 192000),
            channels INTEGER NOT NULL CHECK(channels IN (1,2)),
            bit_depth INTEGER NOT NULL CHECK(bit_depth IN (8,16,24,32)),
            frames INTEGER NOT NULL CHECK(frames>0),
            bytes INTEGER NOT NULL CHECK(bytes BETWEEN 44 AND 67108864),
            PRIMARY KEY(project_id,sha256)
        ) STRICT;

        CREATE TABLE take_originals (
            project_id TEXT NOT NULL,
            take_id TEXT NOT NULL,
            sha256 TEXT NOT NULL,
            PRIMARY KEY(project_id,take_id),
            FOREIGN KEY(project_id,take_id) REFERENCES takes(project_id,id),
            FOREIGN KEY(project_id,sha256) REFERENCES wave_originals(project_id,sha256)
        ) STRICT;
        """,

        Entity("listening_sessions", """
            revision_id TEXT NOT NULL,
            first_take INTEGER NOT NULL,
            second_take INTEGER NOT NULL CHECK(second_take>first_take),
            state TEXT NOT NULL CHECK(json_valid(state)),
            touched INTEGER NOT NULL,
            UNIQUE(project_id,revision_id,first_take,second_take),
            FOREIGN KEY(project_id,revision_id,first_take) REFERENCES takes(project_id,revision_id,take_no),
            FOREIGN KEY(project_id,revision_id,second_take) REFERENCES takes(project_id,revision_id,take_no)
            """),

        """
        CREATE TABLE pronunciation_versions (
            project_id TEXT NOT NULL,
            language_id TEXT NOT NULL,
            version INTEGER NOT NULL CHECK(version>0),
            entries TEXT NOT NULL CHECK(json_valid(entries)),
            PRIMARY KEY(project_id,language_id,version),
            FOREIGN KEY(project_id,language_id) REFERENCES languages(project_id,id)
        ) STRICT;

        CREATE TABLE direction_details (
            project_id TEXT NOT NULL,
            revision_id TEXT NOT NULL,
            details TEXT NOT NULL CHECK(json_valid(details)),
            PRIMARY KEY(project_id,revision_id),
            FOREIGN KEY(project_id,revision_id) REFERENCES revisions(project_id,id)
        ) STRICT;

        CREATE TABLE editor_revisions (
            project_id TEXT NOT NULL,
            revision_id TEXT NOT NULL,
            text_id TEXT NOT NULL,
            direction_id TEXT NOT NULL,
            language_id TEXT NOT NULL,
            lexicon_version INTEGER,
            PRIMARY KEY(project_id,revision_id),
            FOREIGN KEY(project_id,revision_id) REFERENCES revisions(project_id,id),
            FOREIGN KEY(project_id,text_id) REFERENCES revisions(project_id,id),
            FOREIGN KEY(project_id,direction_id) REFERENCES direction_details(project_id,revision_id),
            FOREIGN KEY(project_id,language_id) REFERENCES languages(project_id,id),
            FOREIGN KEY(project_id,language_id,lexicon_version)
                REFERENCES pronunciation_versions(project_id,language_id,version)
        ) STRICT;
        """
    ];

    internal static void Apply(SqliteConnection db, bool creating, params string[] versions)
    {
        using var command = db.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        int current = Convert.ToInt32(command.ExecuteScalar());
        if (current > versions.Length || current < 0 || (current == 0) != creating)
            throw new InvalidDataException("Unsupported project version.");
        if (current == versions.Length) return;

        if (!creating)
        {
            string file = $"{db.DataSource}.v{current}.{Guid.NewGuid():N}.bak";
            using var backup = Open(file, true);
            db.BackupDatabase(backup);
        }

        using var transaction = db.BeginTransaction();
        command.Transaction = transaction;
        for (int i = current; i < versions.Length; i++)
        {
            command.CommandText = versions[i];
            command.ExecuteNonQuery();
            command.CommandText = $"PRAGMA user_version={i + 1}";
            command.ExecuteNonQuery();
        }
        command.CommandText = "PRAGMA foreign_key_check";
        if (command.ExecuteScalar() is not null) throw new InvalidDataException("Invalid references.");
        transaction.Commit();
    }

    internal static SqliteConnection Open(string path, bool create = false)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
            ForeignKeys = true,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }
}
