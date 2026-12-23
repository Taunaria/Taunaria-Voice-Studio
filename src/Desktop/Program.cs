using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using TVS.Application;
using TVS.Storage;

namespace TVS.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args) =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont()
            .StartWithClassicDesktopLifetime(args);
}

public sealed class App : Avalonia.Application
{
    public override void Initialize()
    {
        RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        Styles.Add(new FluentTheme());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var store = new LocalStore();
            desktop.MainWindow = new MainWindow
            {
                DataContext = new Shell(new Studio(store), new WaveReader(store), new AudioPlayer(new SdlOutput()))
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
