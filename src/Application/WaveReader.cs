using System.Buffers.Binary;
using System.Security.Cryptography;
using TVS.Core;

namespace TVS.Application;

public sealed class AudioClip
{
    internal AudioClip(string hash, int rate, int channels, float[] samples, AudioAnalysis analysis)
    {
        Hash = hash;
        Rate = rate;
        Channels = channels;
        Samples = samples;
        Analysis = analysis;
    }

    public string Hash { get; }
    public int Rate { get; }
    public int Channels { get; }
    internal float[] Samples { get; }
    public double Seconds => (double)Samples.Length / Channels / Rate;
    public AudioAnalysis Analysis { get; }
}

public sealed class WaveReader(IAudioAnalysisCache cache)
{
    // Bound the in-memory preview, including expansion of 8-bit PCM to float.
    private const int MaxBytes = 64 * 1024 * 1024;
    private const int MaxSamples = 16 * 1024 * 1024;

    public AudioClip Read(Guid project, Stream source, CancellationToken token = default)
    {
        var bytes = ReadBytes(source, token);
        var (metadata, offset) = Parse(bytes);
        var data = bytes.AsSpan(offset, metadata.Frames * metadata.Channels * (metadata.BitDepth / 8));
        int rate = metadata.SampleRate, channels = metadata.Channels, width = metadata.BitDepth / 8;

        var samples = new float[data.Length / width];
        for (int i = 0; i < samples.Length; i++)
        {
            if ((i & 16383) == 0) token.ThrowIfCancellationRequested();
            var value = data[(i * width)..];
            samples[i] = width switch
            {
                1 => (value[0] - 128) / 128f,
                2 => BinaryPrimitives.ReadInt16LittleEndian(value) / 32768f,
                3 => (value[0] | value[1] << 8 | (sbyte)value[2] << 16) / 8388608f,
                _ => Int(value) / 2147483648f
            };
        }

        var analysis = cache.Read(project, metadata.Sha256);
        if (analysis is null)
        {
            analysis = AudioAnalysis.Measure(samples, rate, channels, token);
            cache.Write(project, metadata.Sha256, analysis);
        }
        return new(metadata.Sha256, rate, channels, samples, analysis);
    }

    public static WaveMetadata Inspect(Stream source, CancellationToken token = default) =>
        Parse(ReadBytes(source, token)).Metadata;

    private static byte[] ReadBytes(Stream source, CancellationToken token)
    {
        if (!source.CanSeek || source.Length - source.Position is < 44 or > MaxBytes)
            throw new InvalidDataException();
        var bytes = new byte[source.Length - source.Position];
        source.ReadExactly(bytes);
        token.ThrowIfCancellationRequested();
        return bytes;
    }

    private static (WaveMetadata Metadata, int DataOffset) Parse(ReadOnlySpan<byte> file)
    {
        if (!file.StartsWith("RIFF"u8) || !file[8..].StartsWith("WAVE"u8) || Int(file[4..]) != file.Length - 8)
            throw new InvalidDataException();

        ReadOnlySpan<byte> format = default;
        int dataOffset = 0, dataSize = 0;
        for (int pos = 12; pos < file.Length;)
        {
            var chunk = file[pos..];
            if (chunk.Length < 8) throw new InvalidDataException();
            int size = Int(chunk[4..]);
            if (size < 0 || size > chunk.Length - 8) throw new InvalidDataException();
            if (chunk.StartsWith("fmt "u8))
            {
                if (!format.IsEmpty || size < 16) throw new InvalidDataException();
                format = chunk.Slice(8, size);
            }
            if (chunk.StartsWith("data"u8))
            {
                if (dataSize != 0 || size == 0) throw new InvalidDataException();
                dataOffset = pos + 8;
                dataSize = size;
            }
            pos += 8 + size + (size & 1);
            if (pos > file.Length) throw new InvalidDataException();
        }

        if (format.IsEmpty || dataSize == 0 || Short(format) != 1) throw new InvalidDataException();
        int channels = Short(format[2..]), rate = Int(format[4..]), bits = Short(format[14..]);
        if (channels is not (1 or 2) || rate is < 8000 or > 192000 || bits is not (8 or 16 or 24 or 32))
            throw new InvalidDataException();
        int width = bits / 8, stride = channels * width;
        if (Short(format[12..]) != stride || Int(format[8..]) != rate * stride ||
            dataSize % stride != 0 || dataSize / width > MaxSamples)
            throw new InvalidDataException();

        return (new(Convert.ToHexString(SHA256.HashData(file)), rate, channels, bits,
            dataSize / stride, file.Length), dataOffset);
    }

    private static int Int(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadInt32LittleEndian(bytes);
    private static int Short(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);
}
