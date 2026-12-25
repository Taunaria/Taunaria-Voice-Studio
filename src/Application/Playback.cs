namespace TVS.Application;

public sealed class Playback
{
    private const double TargetLufs = -23;
    public const float Ceiling = 0.89125094f; // -1 dBFS sample peak

    private Playback(AudioClip clip, double gain) => (Clip, Gain) = (clip, gain);

    public AudioClip Clip { get; }
    public double Gain { get; }
    public static Playback Original(AudioClip clip) => new(clip, 1);

    public static (Playback First, Playback Second) Match(AudioClip first, AudioClip second)
    {
        if (first.Analysis.Lufs is not double a || second.Analysis.Lufs is not double b)
            return (Original(first), Original(second));

        double gainA = Math.Pow(10, (TargetLufs - a) / 20);
        double gainB = Math.Pow(10, (TargetLufs - b) / 20);
        double peak = Math.Max(first.Analysis.Peak * gainA, second.Analysis.Peak * gainB);
        double common = Math.Min(1, Ceiling / peak);
        return (new(first, gainA * common), new(second, gainB * common));
    }

    internal float[] Render(CancellationToken token)
    {
        var result = new float[Clip.Samples.Length];
        for (int i = 0; i < result.Length; i++)
        {
            if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
            result[i] = (float)(Clip.Samples[i] * Gain);
            if (Math.Abs(result[i]) > 1) throw new InvalidDataException();
        }
        return result;
    }
}

public sealed class AudioDeviceException(string message, Exception? inner = null, bool beforeOutput = false)
    : IOException(message, inner)
{
    public bool BeforeOutput { get; } = beforeOutput;
}

public sealed class AudioPlayer(IAudioOutput output) : IAudioPlayer
{
    private readonly object sync = new();
    private readonly SemaphoreSlim device = new(1);
    private CancellationTokenSource? active;

    public void Stop()
    {
        lock (sync) active?.Cancel();
    }

    public async Task PlayAsync(Playback take, bool repeat = false, CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        lock (sync)
        {
            active?.Cancel();
            active = request;
        }

        try
        {
            var token = request.Token;
            await device.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var samples = await Task.Run(() => take.Render(token), token).ConfigureAwait(false);
                do
                {
                    token.ThrowIfCancellationRequested();
                    await output.WriteAsync(samples, take.Clip.Rate, take.Clip.Channels, token).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                } while (repeat);
            }
            finally { device.Release(); }
        }
        finally
        {
            lock (sync) if (active == request) active = null;
        }
    }
}
