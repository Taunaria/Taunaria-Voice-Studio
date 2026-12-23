using System.Text.Json;
using TVS.Application;

namespace TVS.Storage;

public sealed partial class LocalStore
{
    private string CacheFile(Guid project, string hash)
    {
        if (hash.Length != 64 || !hash.All(char.IsAsciiHexDigit)) throw new ArgumentException(nameof(hash));
        return Path.Combine(Folder(project), "cache", $"audio-v{AudioAnalysis.Version}-{hash}.json");
    }

    AudioAnalysis? IAudioAnalysisCache.Read(Guid project, string hash)
    {
        try
        {
            using var input = File.OpenRead(CacheFile(project, hash));
            if (input.Length > 16384) return null;
            var value = JsonSerializer.Deserialize<AudioAnalysis>(input);
            if (value is not { Waveform.Length: AudioAnalysis.Bins } || !Enum.IsDefined(value.State) ||
                value.Waveform.Any(p => p is < 0 or > 1) || value.Peak != value.Waveform.Max()) return null;
            return value.State == Measurement.Measured
                ? value.Lufs is >= -70 and <= 12 && value.Peak > 0 ? value : null
                : value.Lufs == null ? value : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    void IAudioAnalysisCache.Write(Guid project, string hash, AudioAnalysis analysis)
    {
        string path = CacheFile(project, hash);
        string temporary = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            PrivateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(analysis));
            File.Move(temporary, path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A read-only or full cache must not prevent listening.
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
        }
    }
}
