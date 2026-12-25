using System.Globalization;
using TVS.Core;

namespace TVS.Application;

public sealed class Studio(IProjectStore store)
{
    public ICostBook Costs => store;

    public string UiLanguage
    {
        get => store.UiLanguage ?? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? "de" : "en");
        set => store.UiLanguage = value is "en" or "de" ? value : throw new ArgumentException(nameof(value));
    }

    public (Project[] Projects, Guid[] Unavailable) Browse()
    {
        List<Project> projects = [];
        List<Guid> unavailable = [];
        foreach (var id in store.ProjectIds())
        {
            try { projects.Add(store.Load(id)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                unavailable.Add(id);
            }
        }
        return (projects.OrderBy(p => p.Name).ThenBy(p => p.Id).ToArray(), unavailable.ToArray());
    }

    public Project Resume(Guid id) => store.Load(id);
    public Project Create(string name) => store.Create(Validate(name));
    public Project AddCharacter(Guid project, string name) => store.AddCharacter(project, Validate(name));
    public Project Select(Guid project, Guid? character, Guid language) => store.Remember(project, character, language);

    public (CharacterDetails Details, VoiceProfile[] Profiles) CharacterLibrary(Guid project, Guid character) =>
        store.CharacterLibrary(project, character);
    public void AssignProfile(Guid project, Guid character, Guid? profile) =>
        store.AssignProfile(project, character, profile);
    public void CreateAndAssignProfile(Guid project, Guid character, string name) =>
        store.CreateAndAssignProfile(project, character, Validate(name));
    public void SavePortrait(Guid project, Guid character, byte[]? portrait) =>
        store.SavePortrait(project, character, portrait);
    public ScriptLibrary ReadScripts(Guid project, bool verifyMedia = false, CancellationToken token = default) =>
        store.ReadScripts(project, verifyMedia, token);
    public ImportPreview PreviewImport(Guid project, Guid character, string path, CancellationToken token = default)
    {
        path = Path.GetFullPath(path);
        var rows = Manifest.Read(path);
        return store.PreviewImport(project, character, Path.GetDirectoryName(path)!, rows, token);
    }
    public void Import(ImportPreview preview, CancellationToken token = default) => store.Import(preview, token);

    public DialogEditorState ReadDialog(Guid project, Guid character, ScriptKey key) =>
        store.ReadDialog(project, character, key);
    public DialogEditorState SaveDialog(Guid project, Guid character, ScriptKey key, Guid? expectedRevision,
        int expectedLexicon, DialogDraft draft)
    {
        DialogEditing.Validate(draft);
        return store.SaveDialog(project, character, key, expectedRevision, expectedLexicon, draft);
    }

    public DialogEditorState RestoreDialog(Guid project, Guid character, ScriptKey key, Guid expectedRevision, Guid restore) =>
        store.RestoreDialog(project, character, key, expectedRevision, restore);

    public PairHistory[] History(Guid project, Guid character, Guid language) =>
        store.History(project, character, language);
    public ListeningSession OpenPair(Guid project, TakePair pair) =>
        store.OpenPair(project, pair, Random.Shared.Next(2) == 1);
    public ListeningSession ChangeReview(Guid project, ListeningSession session, ReviewChange change) =>
        store.ChangeReview(project, session.Id, session.Version, change);
    public TakeSource[] Reveal(Guid project, Guid session) => store.Reveal(project, session);

    public AudioClip ReadClip(Guid project, string hash, WaveReader reader, CancellationToken token)
    {
        using var stream = store.OpenOriginal(project, hash);
        var clip = reader.Read(project, stream, token);
        if (clip.Hash != hash) throw new InvalidDataException();
        return clip;
    }

    private static string Validate(string name) =>
        name.Trim() is { Length: > 0 and <= 80 } clean && !clean.Any(char.IsControl)
            ? clean : throw new ArgumentException(nameof(name));
}
