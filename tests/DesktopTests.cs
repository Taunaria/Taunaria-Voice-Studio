using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using TVS.Application;
using TVS.Desktop;
using TVS.Storage;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(TVS.Tests.DesktopTests))]

namespace TVS.Tests;

public sealed partial class DesktopTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .WithInterFont().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [AvaloniaFact]
    public void LocalizedCatalogAndResumeThroughWindow()
    {
        var root = Directory.CreateTempSubdirectory("tvs-ui-");
        try
        {
            var store = new LocalStore(root.FullName);
            var studio = new Studio(store) { UiLanguage = "de" };
            var shell = new Shell(studio, new WaveReader(store), new AudioPlayer(new SdlOutput()));
            var window = new MainWindow { DataContext = shell };
            window.Show();
            try
            {
                Click(window, shell.BeginCommand);
                Enter(window, "Nordlicht");
                Click(window, shell.SaveCommand);
                Click(window, shell.BeginCommand);
                Enter(window, "Alex");
                Click(window, shell.SaveCommand);
                Assert.Equal("Alex", Assert.Single(shell.Cast).Name);
                Click(window, shell.NavigateCommand, "projects");
                Click(window, shell.BeginCommand);
                Enter(window, "Fernweh");
                Click(window, shell.SaveCommand);
                Click(window, shell.NavigateCommand, "projects");
                Capture(window, "Projekte", "de");
                Click(window, shell.SwitchCommand, "en");
                Capture(window, "Projects", "en");
                var resume = window.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.DataContext is Card { Name: "Nordlicht" });
                Press(window, resume);
                Assert.Equal("Character library", shell.Title);
                Assert.True(Assert.Single(shell.Cast).Active);
                var script = window.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.DataContext is LocaleRow { Tag: "EN" });
                Press(window, script);
                Click(window, shell.SwitchCommand, "de");
                Assert.Equal("Figurenbibliothek", shell.Title);
                Assert.Contains(shell.Languages, l => l.Active && l.Tag == "EN");
                Capture(window, "Figurenbibliothek", "cast");
            }
            finally { window.Close(); }
            var restored = new Shell(new Studio(new LocalStore(root.FullName)), new WaveReader(store), new AudioPlayer(new SdlOutput()));
            Assert.True(restored.German);
            restored.Cards.Single(c => c.Name == "Nordlicht").Open.Execute(null);
            Assert.Contains(restored.Languages, l => l.Active && l.Tag == "EN");
            Assert.Equal("Alex", Assert.Single(restored.Cast).Name);
        }
        finally { root.Delete(true); }
    }

    private sealed class MissingDevice : IAudioOutput
    {
        public Task WriteAsync(float[] samples, int rate, int channels, CancellationToken token) =>
            throw new AudioDeviceException("No device");
    }

    [AvaloniaFact]
    public async Task LocalPreviewHasLocalizedControlsAndSurvivesDeviceFailure()
    {
        var root = Directory.CreateTempSubdirectory("tvs-preview-");
        var store = new LocalStore(root.FullName);
        var studio = new Studio(store) { UiLanguage = "de" };
        studio.Create("Nordlicht");
        var shell = new Shell(studio, new WaveReader(store), new AudioPlayer(new MissingDevice()));
        var window = new MainWindow { DataContext = shell };
        try
        {
            window.Show();
            shell.Cards.Single().Open.Execute(null);
            Click(window, shell.NavigateCommand, "voices");
            var preview = Assert.IsType<AudioPreview>(shell.Preview);
            var path = Path.Combine(root.FullName, "private.wav");
            File.WriteAllBytes(path, AudioTests.Tone(0.5, 72000, envelope: true));
            await preview.LoadAsync(0, path);
            File.WriteAllBytes(path, AudioTests.Tone(0.25, 86400, envelope: true));
            await preview.LoadAsync(1, path);
            Assert.True(preview.Matching);
            Capture(window, "Lokale Hörprobe", "audio-de");
            Click(window, shell.SwitchCommand, "en");
            Capture(window, "Local preview", "audio-en");
            Click(window, preview.PlayCommand, "2");
            await preview.PlayCommand.ExecutionTask!;
            Assert.Equal(shell.Text.DeviceError, preview.Message);
            Assert.False(preview.Active);
            Assert.True(preview.CanPlaySecond);
            File.WriteAllBytes(path, AudioTests.Tone(0));
            await preview.LoadAsync(0, path);
            Assert.Contains("Silent", preview.FirstInfo);
            Assert.False(preview.Matching);
            Assert.Equal(shell.Text.NoMatch, preview.Message);
            File.WriteAllBytes(path, [1, 2]);
            await preview.LoadAsync(1, path);
            Assert.Equal(shell.Text.FileError, preview.Message);
            Click(window, shell.NavigateCommand, "projects");
            Assert.Null(shell.Preview);
        }
        finally
        {
            window.Close();
            root.Delete(true);
        }
    }

    private static void Enter(Window window, string name)
    {
        var box = window.FindControl<TextBox>("NameEditor")!;
        box.Focus();
        window.KeyTextInput(name);
        Assert.Equal(name, box.Text);
    }

    private static void Click(Window window, System.Windows.Input.ICommand command, string? parameter = null)
    {
        var button = window.GetVisualDescendants().OfType<Button>()
            .First(b => b.IsVisible && b.Command == command && Equals(b.CommandParameter, parameter));
        Press(window, button);
    }

    private static void Press(Window window, Button button)
    {
        window.UpdateLayout();
        var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
        window.MouseMove(point);
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
        window.UpdateLayout();
    }

    private static void Capture(Window window, string title, string name)
    {
        window.MouseMove(new Point(1, 1));
        window.UpdateLayout();
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), b => b.IsVisible && b.Text == title);
        using var bitmap = window.CaptureRenderedFrame();
        Assert.NotNull(bitmap);
        if (Environment.GetEnvironmentVariable("TVS_SCREENSHOTS") is { Length: > 0 } path)
        {
            Directory.CreateDirectory(path);
            string issue = name.StartsWith("budget-") ? "1244" : name.StartsWith("blind-") ? "1242" : name.StartsWith("audio-") ? "1241" :
                name.StartsWith("library-") || name.StartsWith("import-") ? "1240" : "1239";
            bitmap.Save(Path.Combine(path, $"TVS-{issue}-{name}.png"));
        }
    }
}
