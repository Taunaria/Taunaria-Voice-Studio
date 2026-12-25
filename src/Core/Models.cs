namespace TVS.Core;

public sealed record Character(Guid Id, string Name);
public sealed record Language(Guid Id, string Tag);
public sealed record Project(Guid Id, string Name, Character[] Characters, Language[] Languages,
    Guid? LastCharacter, Guid? LastLanguage, int DialogCount);

public sealed record SynthesisRequest(Guid RevisionId, Guid ProfileVersionId, string Text, string LanguageTag,
    string VoiceId, string ModelId);
