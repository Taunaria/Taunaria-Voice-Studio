using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace TVS.Desktop;

public partial class MainWindow : Window
{
    public MainWindow() => InitializeComponent();

    protected override void OnClosed(EventArgs e)
    {
        (DataContext as Shell)?.Preview?.Stop();
        base.OnClosed(e);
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
