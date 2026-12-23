using System.Security.Cryptography;
using TVS.Application;
using TVS.Desktop;
using TVS.Storage;
using Xunit;

namespace TVS.Tests;

public sealed class AudioTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("tvs-audio-");
    private readonly LocalStore store;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private readonly Guid project;
    private readonly WaveReader reader;

    public AudioTests()
    {
        store = new LocalStore(root.FullName);
        project = store.Create("Audio").Id;
        reader = new(store);
    }

    public void Dispose() => root.Delete(true);

    internal static byte[] Tone(double amplitude, int frames = 48000, bool transient = false,
        bool envelope = false)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write("RIFF"u8);
        writer.Write(36 + frames * 2);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(48000);
        writer.Write(96000);
        writer.Write((short)2);
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(frames * 2);
        for (int i = 0; i < frames; i++)
        {
            double level = envelope ? Math.Pow(Math.Sin(i * Math.PI * 4 / frames), 2) *
                (0.65 + 0.3 * Math.Cos(i * 0.0007)) : 1;
            writer.Write(transient && i == frames / 2 ? short.MaxValue :
                (short)Math.Round(amplitude * level * 32767 * Math.Sin(2 * Math.PI * i / 48)));
        }
        return buffer.ToArray();
    }

    private AudioClip Read(byte[] data) => reader.Read(project, new MemoryStream(data), Token);

    [Fact]
    public async Task SixDbPairAndRestartPreserveOriginals()
    {
        var path = Path.Combine(root.FullName, "source.wav");
        var bytes = Tone(0.5);
        File.WriteAllBytes(path, bytes);
        AudioClip first;
        using (var file = File.OpenRead(path)) first = reader.Read(project, file, Token);
        var second = Read(Tone(0.5 * Math.Pow(10, -6.0 / 20)));
        double a = first.Analysis.Lufs!.Value, b = second.Analysis.Lufs!.Value;
        Assert.InRange(a, -9.1, -8.9); // 1 kHz mono sine at -6.02 dBFS
        Assert.InRange(a - b, 5.99, 6.01);
        var pair = Playback.Match(first, second);
        var output = new Capture();
        var player = new AudioPlayer(output);
        await player.PlayAsync(pair.First, cancellation: Token);
        await player.PlayAsync(pair.Second, cancellation: Token);
        var x = output.Results[0];
        var y = output.Results[1];
        Assert.InRange(Math.Abs(x.Lufs!.Value - y.Lufs!.Value), 0, 1);
        Assert.InRange(x.Lufs.Value, -23.01, -22.99);
        Assert.True(Math.Max(x.Peak, y.Peak) <= Playback.Ceiling);
        await player.PlayAsync(Playback.Original(first), cancellation: Token);
        Assert.Equal(a, output.Results[2].Lufs);
        var restarted = new WaveReader(new LocalStore(root.FullName));
        using var reopened = File.OpenRead(path);
        string hash = Convert.ToHexString(SHA256.HashData(bytes));
        Assert.Equal(hash, restarted.Read(project, reopened, Token).Hash);
        Assert.Equal(hash, first.Hash);
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"input {a:F5}/{b:F5} LUFS, output {x.Lufs:F5}/{y.Lufs:F5} LUFS, peaks {x.Peak:F6}/{y.Peak:F6}, SHA256 {hash}");
    }

    [Fact]
    public async Task OneTransientAttenuatesBothTakesEqually()
    {
        var first = Read(Tone(0.01, transient: true));
        var second = Read(Tone(0.2));
        var pair = Playback.Match(first, second);
        var output = new Capture();
        var player = new AudioPlayer(output);
        await player.PlayAsync(pair.First, cancellation: Token);
        await player.PlayAsync(pair.Second, cancellation: Token);
        var a = output.Results[0];
        var b = output.Results[1];
        Assert.InRange(a.Peak, Playback.Ceiling - 0.00001f, Playback.Ceiling);
        Assert.True(b.Peak < Playback.Ceiling);
        Assert.True(b.Lufs < -23);
        Assert.True(Math.Abs(a.Lufs!.Value - b.Lufs!.Value) < 0.01);
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"transient {a.Lufs:F5}/{b.Lufs:F5} LUFS, peaks {a.Peak:F6}/{b.Peak:F6}");
    }

    [Fact]
    public void RejectsBrokenPcmAndFlagsUnmeasurableAudio()
    {
        var silence = Read(Tone(0));
        Assert.Equal(Measurement.Silent, silence.Analysis.State);
        var brief = Read(Tone(0.1, 19199));
        Assert.Equal(Measurement.TooShort, brief.Analysis.State);
        Assert.Null(brief.Analysis.Lufs);
        Assert.Equal(Measurement.Measured, Read(Tone(0.1, 19200)).Analysis.State);
        Assert.Equal(1, Playback.Match(brief, Read(Tone(0.2))).Second.Gain);
        var bad = Tone(0.1);
        Assert.Throws<InvalidDataException>(() => Read(bad[..^1]));
        bad[20] = 3;
        Assert.Throws<InvalidDataException>(() => Read(bad));
    }

    [Fact]
    public void CacheUsesHashAndVersionAndRecoversAfterCorruption()
    {
        var bytes = Tone(0.5, envelope: true);
        var clip = Read(bytes);
        string folder = Path.Combine(root.FullName, project.ToString(), "cache");
        var path = Assert.Single(Directory.GetFiles(folder));
        Assert.EndsWith($"audio-v{AudioAnalysis.Version}-{clip.Hash}.json", path);
        Assert.Equal(AudioAnalysis.Bins, clip.Analysis.Waveform.Length);
        Assert.True(clip.Analysis.Waveform.Min() < clip.Analysis.Peak / 2);
        File.SetLastWriteTimeUtc(path, DateTime.UnixEpoch);
        Assert.Equal(clip.Analysis.Waveform, Read(bytes).Analysis.Waveform);
        Assert.Equal(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(path));
        File.WriteAllText(path, "{");
        Assert.Equal(clip.Analysis.Lufs, Read(bytes).Analysis.Lufs);
        Assert.True(File.ReadAllText(path).Length > 1);
        Read(Tone(0.25));
        Assert.Equal(2, Directory.GetFiles(folder).Length);
        var other = store.Create("Other").Id;
        reader.Read(other, new MemoryStream(bytes), Token);
        Assert.Single(Directory.GetFiles(Path.Combine(root.FullName, other.ToString(), "cache")));
    }

    private sealed class Capture : IAudioOutput
    {
        public readonly List<AudioAnalysis> Results = [];
        public Task WriteAsync(float[] samples, int rate, int channels, CancellationToken token)
        {
            Results.Add(AudioAnalysis.Measure(samples, rate, channels, token));
            return Task.CompletedTask;
        }
    }

    private sealed class BlockingOutput : IAudioOutput
    {
        public readonly TaskCompletionSource First = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Third = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int writes, active;

        public async Task WriteAsync(float[] samples, int rate, int channels, CancellationToken token)
        {
            Assert.Equal(1, Interlocked.Increment(ref active));
            try
            {
                if (++writes == 1) First.SetResult();
                if (writes == 2) return;
                if (writes == 3) Third.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            finally { Interlocked.Decrement(ref active); }
        }
    }

    [Fact]
    public async Task SwitchLoopStopAndTokenCancellationNeverOverlap()
    {
        var output = new BlockingOutput();
        var player = new AudioPlayer(output);
        var take = Playback.Original(Read(Tone(0.2)));
        var original = player.PlayAsync(take, cancellation: Token);
        await output.First.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        var repeating = player.PlayAsync(Playback.Original(Read(Tone(0.3))), true, cancellation: Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => original);
        await output.Third.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
        player.Stop();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repeating);
        using var cancel = new CancellationTokenSource();
        var pending = player.PlayAsync(take, cancellation: cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    [Fact]
    public async Task NativeOutputWhenExplicitlyEnabled()
    {
        if (Environment.GetEnvironmentVariable("TVS_AUDIO_CHECK") != "1")
            Assert.Skip("Enable TVS_AUDIO_CHECK=1 for a native audio device check.");
        var device = new SdlOutput();
        var player = new AudioPlayer(device);
        await player.PlayAsync(Playback.Original(Read(Tone(0.001, 24000))), cancellation: Token);
        Assert.Equal(OperatingSystem.IsMacOS() ? "coreaudio" : "wasapi", device.Driver);
        TestContext.Current.TestOutputHelper!.WriteLine($"Native playback {device.Driver}, 48000 Hz mono, 24000 frames");
    }
}
