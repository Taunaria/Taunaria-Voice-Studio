namespace TVS.Application;

public enum Measurement { Measured, Silent, TooShort }

public sealed record AudioAnalysis(Measurement State, double? Lufs, float Peak, float[] Waveform)
{
    public const int Version = 1;
    public const int Bins = 256;

    public static AudioAnalysis Measure(ReadOnlySpan<float> samples, int rate, int channels,
        CancellationToken token = default)
    {
        if (rate is < 8000 or > 192000 || channels is not (1 or 2) ||
            samples.IsEmpty || samples.Length % channels != 0) throw new ArgumentException();

        int frames = samples.Length / channels;
        var waveform = new float[Bins];
        var filters = Enumerable.Range(0, channels).Select(_ => new KWeight(rate)).ToArray();
        // BS.1770 integrated loudness: 400 ms windows at 100 ms intervals.
        int window = (int)Math.Round(rate * 0.4);
        var energies = new double[window];
        var blocks = new List<double>();
        double sum = 0;
        int end = window;
        for (int frame = 0; frame < frames; frame++)
        {
            if ((frame & 8191) == 0) token.ThrowIfCancellationRequested();
            int bin = (int)((long)frame * Bins / frames);
            double energy = 0;
            for (int c = 0; c < channels; c++)
            {
                float sample = samples[frame * channels + c];
                waveform[bin] = Math.Max(waveform[bin], Math.Abs(sample));
                double weighted = filters[c].Apply(sample);
                energy += weighted * weighted;
            }
            int index = frame % window;
            sum += energy - energies[index];
            energies[index] = energy;
            if (frame + 1 == end)
            {
                blocks.Add(sum / window);
                end = window + (int)Math.Round(blocks.Count * (rate / 10.0));
            }
        }

        float peak = waveform.Max();
        if (peak == 0) return new(Measurement.Silent, null, peak, waveform);
        if (blocks.Count == 0) return new(Measurement.TooShort, null, peak, waveform);
        blocks.RemoveAll(e => e < Math.Pow(10, (-70 + 0.691) / 10));
        if (blocks.Count == 0) return new(Measurement.Silent, null, peak, waveform);
        double relativeGate = blocks.Average() / 10;
        double lufs = -0.691 + 10 * Math.Log10(blocks.Where(e => e >= relativeGate).Average());
        return new(Measurement.Measured, lufs, peak, waveform);
    }

    // One high shelf and one RLB high-pass per channel, adapted to the source sample rate.
    private sealed class KWeight(int rate)
    {
        private readonly Biquad shelf = Shelf(rate);
        private readonly Biquad highPass = HighPass(rate);

        public double Apply(double x) => highPass.Apply(shelf.Apply(x));

        private static Biquad Shelf(int rate)
        {
            double k = Math.Tan(Math.PI * 1681.974450955533 / rate);
            double q = 0.7071752369554196;
            double vh = Math.Pow(10, 3.999843853973347 / 20);
            double vb = Math.Pow(vh, 0.4996667741545416);
            double a = 1 + k / q + k * k;
            return new((vh + vb * k / q + k * k) / a, 2 * (k * k - vh) / a,
                (vh - vb * k / q + k * k) / a, 2 * (k * k - 1) / a, (1 - k / q + k * k) / a);
        }

        private static Biquad HighPass(int rate)
        {
            double k = Math.Tan(Math.PI * 38.13547087602444 / rate);
            double q = 0.5003270373238773;
            double a = 1 + k / q + k * k;
            return new(1, -2, 1, 2 * (k * k - 1) / a, (1 - k / q + k * k) / a);
        }
    }

    private sealed class Biquad(double b0, double b1, double b2, double a1, double a2)
    {
        private double z1, z2;
        public double Apply(double x)
        {
            double y = b0 * x + z1;
            z1 = b1 * x - a1 * y + z2;
            z2 = b2 * x - a2 * y;
            return y;
        }
    }
}
