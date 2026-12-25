using Microsoft.Data.Sqlite;
using TVS.Core;

namespace TVS.Storage;

public sealed partial class LocalStore
{
    public (CharacterDetails Details, VoiceProfile[] Profiles) CharacterLibrary(Guid projectId, Guid characterId) =>
        Access<(CharacterDetails, VoiceProfile[])>(Folder(projectId), projectId, false, false, (db, _) =>
        {
            RequireCharacter(db, projectId, characterId);
            using var command = Command(db, """
                SELECT profile_id,portrait FROM character_details WHERE project_id=$p AND character_id=$c;
                SELECT id,name FROM voice_profiles WHERE project_id=$p ORDER BY name,id;
                """, ("$p", projectId), ("$c", characterId));
            using var rows = command.ExecuteReader();
            var details = rows.Read()
                ? new CharacterDetails(rows.IsDBNull(0) ? null : rows.GetGuid(0), rows.IsDBNull(1) ? null : (byte[])rows[1])
                : new CharacterDetails(null, null);
            rows.NextResult();
            var profiles = new List<VoiceProfile>();
            while (rows.Read()) profiles.Add(new(rows.GetGuid(0), rows.GetString(1)));
            return (details, [.. profiles]);
        });

    public void AssignProfile(Guid projectId, Guid characterId, Guid? profileId) =>
        UpdateProfile(projectId, characterId, _ => profileId);

    public void CreateAndAssignProfile(Guid projectId, Guid characterId, string name) =>
        UpdateProfile(projectId, characterId, db =>
        {
            var profileId = Guid.NewGuid();
            Execute(db, """
                INSERT INTO voice_profiles(id,project_id,name) VALUES($id,$p,$name);
                INSERT INTO profile_versions(id,project_id,profile_id) VALUES($v,$p,$id);
                """, ("$id", profileId), ("$p", projectId), ("$name", name), ("$v", Guid.NewGuid()));
            return profileId;
        });

    private void UpdateProfile(Guid project, Guid character, Func<SqliteConnection, Guid?> profile) =>
        Access(Folder(project), project, false, true, (db, _) =>
        {
            RequireCharacter(db, project, character);
            Execute(db, """
                INSERT INTO character_details(project_id,character_id,profile_id) VALUES($p,$c,$value)
                ON CONFLICT(project_id,character_id) DO UPDATE SET profile_id=excluded.profile_id;
                """, ("$p", project), ("$c", character), ("$value", profile(db)));
            return true;
        });

    public void SavePortrait(Guid projectId, Guid characterId, byte[]? portrait) =>
        Access(Folder(projectId), projectId, false, true, (db, _) =>
        {
            RequireCharacter(db, projectId, characterId);
            Execute(db, """
                INSERT INTO character_details(project_id,character_id,portrait) VALUES($p,$c,$value)
                ON CONFLICT(project_id,character_id) DO UPDATE SET portrait=excluded.portrait;
                """, ("$p", projectId), ("$c", characterId), ("$value", portrait));
            return true;
        });

    private static void RequireCharacter(SqliteConnection db, Guid project, Guid character)
    {
        if (Scalar(db, "SELECT 1 FROM characters WHERE project_id=$p AND id=$c",
            ("$p", project), ("$c", character)) is null)
            throw new InvalidDataException("Character does not belong to this project.");
    }
}
