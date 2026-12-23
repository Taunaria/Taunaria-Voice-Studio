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
