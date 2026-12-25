using TVS.Core;

namespace TVS.Application;

public interface IAudioPlayer
{
    Task PlayAsync(Playback take, bool repeat = false, CancellationToken cancellation = default);
    void Stop();
}

public interface IAudioOutput
{
    Task WriteAsync(float[] samples, int rate, int channels, CancellationToken cancellation);
}

public interface IAudioAnalysisCache
{
    AudioAnalysis? Read(Guid project, string hash);
    void Write(Guid project, string hash, AudioAnalysis analysis);
}

public interface IProjectStore : ICostBook
{
    DialogEditorState ReadDialog(Guid project, Guid character, ScriptKey key);
    DialogEditorState SaveDialog(Guid project, Guid character, ScriptKey key, Guid? expectedRevision,
        int expectedLexicon, DialogDraft draft);
    DialogEditorState RestoreDialog(Guid project, Guid character, ScriptKey key, Guid expectedRevision, Guid restore);
    PairHistory[] History(Guid project, Guid character, Guid language);
    ListeningSession OpenPair(Guid project, TakePair pair, bool reverse);
    ListeningSession ChangeReview(Guid project, Guid session, int version, ReviewChange change);
    TakeSource[] Reveal(Guid project, Guid session);
    Stream OpenOriginal(Guid project, string hash);
    string? UiLanguage { get; set; }
    IEnumerable<Guid> ProjectIds();
    Project Load(Guid id);
    Project Create(string name);
    Project AddCharacter(Guid projectId, string name);
    Project Remember(Guid projectId, Guid? characterId, Guid languageId);
    (CharacterDetails Details, VoiceProfile[] Profiles) CharacterLibrary(Guid projectId, Guid characterId);
    void AssignProfile(Guid projectId, Guid characterId, Guid? profileId);
    void CreateAndAssignProfile(Guid projectId, Guid characterId, string name);
    void SavePortrait(Guid projectId, Guid characterId, byte[]? portrait);
    ScriptLibrary ReadScripts(Guid projectId, bool verifyMedia, CancellationToken token);
    ImportPreview PreviewImport(Guid projectId, Guid characterId, string folder, ImportRow[] rows,
        CancellationToken cancellation);
    void Import(ImportPreview preview, CancellationToken cancellation);
}
