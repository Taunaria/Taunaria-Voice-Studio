using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using TVS.Application;

namespace TVS.Desktop;

public sealed class Waveform : Control
{
    public static readonly StyledProperty<AudioClip?> RecordingProperty =
        AvaloniaProperty.Register<Waveform, AudioClip?>(nameof(Recording));

    public AudioClip? Recording
    {
        get => GetValue(RecordingProperty);
        set => SetValue(RecordingProperty, value);
    }

    static Waveform() => AffectsRender<Waveform>(RecordingProperty);

    public override void Render(DrawingContext context)
    {
        double middle = Bounds.Height / 2;
        context.DrawLine(new Pen(Brushes.SlateGray), new(0, middle), new(Bounds.Width, middle));
        if (Recording?.Analysis is not { Peak: > 0 } analysis) return;
        double step = Bounds.Width / analysis.Waveform.Length;
        var pen = new Pen(new SolidColorBrush(Color.Parse("#1EE3D1")), Math.Max(1, step * 0.8));
        for (int i = 0; i < analysis.Waveform.Length; i++)
        {
            double x = step * (i + 0.5);
            double height = middle * analysis.Waveform[i] / analysis.Peak;
            context.DrawLine(pen, new(x, middle - height), new(x, middle + height));
        }
    }
}
