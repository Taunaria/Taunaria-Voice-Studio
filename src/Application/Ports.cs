using TVS.Core;

namespace TVS.Application;

public interface IAudioPlayer
{
    Task PlayAsync(Stream audio, CancellationToken cancellation);
}

public interface IVoiceProvider
{
    Task SynthesizeAsync(SynthesisRequest request, Stream destination, CancellationToken cancellation);
}

public interface IProjectStore
{
    string? UiLanguage { get; set; }
    IEnumerable<Guid> ProjectIds();
    Project Load(Guid id);
    Project Create(string name);
    Project AddCharacter(Guid projectId, string name);
    Project Remember(Guid projectId, Guid? characterId, Guid languageId);
}
