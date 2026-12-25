using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace TVS.Desktop;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    protected override void OnClosed(EventArgs e)
    {
        if (DataContext is Shell shell)
        {
            shell.Preview?.Stop();
            shell.CloseLibrary();
        }
        base.OnClosed(e);
    }

    private async void ChoosePortrait(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not Shell shell) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = shell.Text.ChoosePortrait,
            FileTypeFilter = [new FilePickerFileType("PNG / JPEG") { Patterns = ["*.png", "*.jpg", "*.jpeg"] }]
        });
        using var file = files.FirstOrDefault();
        if (file?.TryGetLocalPath() is { } path && shell.InCast) shell.LoadPortrait(path);
    }

    private async void ChooseManifest(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not Shell shell) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = shell.Text.Manifest,
            FileTypeFilter = [new FilePickerFileType("CSV / JSON") { Patterns = ["*.csv", "*.json"] }]
        });
        using var file = files.FirstOrDefault();
        if (file?.TryGetLocalPath() is { } path && shell.InDialogs) await shell.LoadImportAsync(path);
    }

    private async void ChooseWave(object? sender, RoutedEventArgs args)
    {
        if (sender is not Button { DataContext: AudioPreview preview, Tag: string slot }) return;
        preview.Stop();
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = preview.Text.Choose,
            FileTypeFilter = [new FilePickerFileType("PCM WAV") { Patterns = ["*.wav", "*.wave"] }]
        });
        using var file = files.FirstOrDefault();
        if (file?.TryGetLocalPath() is { } path && (DataContext as Shell)?.Preview == preview)
            await preview.LoadAsync(slot == "1" ? 0 : 1, path);
    }
}
