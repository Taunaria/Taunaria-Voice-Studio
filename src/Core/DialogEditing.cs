namespace TVS.Core;

public sealed record Direction(string Notes, string Emotion = "", string Emphasis = "",
    int TempoPercent = 100, int PauseAfter = 0, int PauseMilliseconds = 0);

public sealed record Pronunciation(string Term, string Spoken);
public sealed record Lexicon(int Version, Pronunciation[] Entries);
public sealed record DialogRevision(ScriptVersion Script, Guid TextId, Guid DirectionId,
    Direction Direction, Lexicon Lexicon, bool RequiresApproval);
public sealed record DialogEditorState(DialogRevision[] History, Lexicon LatestLexicon)
{
    public DialogRevision? Current => History.FirstOrDefault();
}

public sealed record DialogDraft(string Text, Direction Direction, Pronunciation[] Pronunciations);

[Flags]
public enum DirectionFeatures
{
    None = 0, Emotion = 1, Emphasis = 2, Tempo = 4, Pause = 8, Lexicon = 16, Notes = 32
}
