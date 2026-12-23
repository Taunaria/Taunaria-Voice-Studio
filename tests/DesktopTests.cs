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

public sealed class DesktopTests
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .WithInterFont().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    [AvaloniaFact]
    public void LocalizedCatalogAndResumeThroughWindow()
    {
        var root = Directory.CreateTempSubdirectory("tvs-ui-");
        try
        {
            var studio = new Studio(new LocalStore(root.FullName)) { UiLanguage = "de" };
            var shell = new Shell(studio);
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
                Assert.Equal("Characters", shell.Title);
                Assert.True(Assert.Single(shell.Cast).Active);
                var script = window.GetVisualDescendants().OfType<Button>()
                    .Single(b => b.DataContext is LocaleRow { Tag: "EN" });
                Press(window, script);
                Click(window, shell.SwitchCommand, "de");
                Assert.Equal("Figuren", shell.Title);
                Assert.Contains(shell.Languages, l => l.Active && l.Tag == "EN");
                Capture(window, "Figuren", "cast");
            }
            finally { window.Close(); }
            var restored = new Shell(new Studio(new LocalStore(root.FullName)));
            Assert.True(restored.German);
            restored.Cards.Single(c => c.Name == "Nordlicht").Open.Execute(null);
            Assert.Contains(restored.Languages, l => l.Active && l.Tag == "EN");
            Assert.Equal("Alex", Assert.Single(restored.Cast).Name);
        }
        finally { root.Delete(true); }
    }

    private static void Enter(Window window, string name)
    {
        var box = window.GetVisualDescendants().OfType<TextBox>().Single(b => b.IsVisible);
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
            bitmap.Save(Path.Combine(path, $"TVS-1239-{name}.png"));
        }
    }
}
