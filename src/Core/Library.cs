namespace TVS.Core;

public sealed record VoiceProfile(Guid Id, string Name);
public sealed record CharacterDetails(Guid? ProfileId, byte[]? Portrait);
public sealed record ScriptVersion(Guid Id, int Number, string Text, string Status, string Direction);
public sealed record ScriptKey(string GameKey, string Variant, string Language);
public sealed record WaveMetadata(string Sha256, int SampleRate, int Channels, int BitDepth, int Frames, long Bytes);

public enum MediaState { Unchecked, Verified, Missing, Damaged }
public sealed record OriginalTake(int Number, WaveMetadata Metadata, MediaState State);
public sealed record ScriptEntry(Guid CharacterId, ScriptKey Key, ScriptVersion Revision, OriginalTake[] Takes);
public sealed record ScriptLibrary(ScriptEntry[] Entries, int UntrackedOriginals);

public sealed record ManifestRow(ScriptKey Key, string Text, string Status, string Direction, string? Wav);
public enum ImportText { New, Revision, Unchanged }
public enum ImportAudio { None, New, Unchanged }
public enum ImportProblem
{
    InvalidManifest, InvalidRow, DuplicateRow, WrongCharacter, MissingWave, InvalidWave, DamagedOriginal,
    StalePreview, StorageFailure
}

public sealed record ImportRow(int Number, ManifestRow Source, ImportText? Text = null,
    ImportAudio Audio = ImportAudio.None, ImportProblem? Problem = null, WaveMetadata? Wave = null,
    Guid? RevisionId = null, Guid? ProfileVersionId = null);

public sealed record ImportPreview(Guid ProjectId, Guid CharacterId, string Directory, ImportRow[] Rows)
{
    public bool CanCommit => Rows.Length > 0 && Rows.All(row => row.Problem is null && row.Text.HasValue);
}

public sealed class ImportException(ImportProblem problem, Exception? inner = null)
    : Exception(problem.ToString(), inner)
{
    public ImportProblem Problem { get; } = problem;
}
