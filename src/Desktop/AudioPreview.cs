using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TVS.Application;

namespace TVS.Desktop;

public sealed partial class AudioPreview(Guid project, WaveReader reader, IAudioPlayer player, Labels text)
    : ObservableObject
{
    private readonly AudioClip?[] clips = new AudioClip?[2];
    private CancellationTokenSource? loading;
    private int generation;
    private int playing = -1;
    private bool deviceError, fileError;
    public Labels Text { get; private set; } = text;
    public AudioClip? First => clips[0];
    public AudioClip? Second => clips[1];
    public bool CanMatch => First?.Analysis.Lufs != null && Second?.Analysis.Lufs != null;
    public bool Matching { get => CanMatch && Match; set => Match = value; }
    public bool Busy => loading != null;
    public bool Active => playing >= 0;
    public bool PlayingFirst => playing == 0;
    public bool PlayingSecond => playing == 1;
    public bool CanPlayFirst => !Busy && First != null;
    public bool CanPlaySecond => !Busy && Second != null;
    public string FirstInfo => Info(First);
    public string SecondInfo => Info(Second);
    public string Message => deviceError ? Text.DeviceError : fileError ? Text.FileError :
        Busy ? Text.Loading : Active ? $"{Text.Playing} · Take {playing + 1}" :
        First != null && Second != null && !CanMatch ? Text.NoMatch : Text.PreviewHint;

    [ObservableProperty] private bool repeat;
    [ObservableProperty] private bool match = true;
    partial void OnMatchChanged(bool value) => Stop();
    partial void OnRepeatChanged(bool value) => Stop();

    private string Info(AudioClip? clip)
    {
        if (clip == null) return Text.EmptyTake;
        var level = clip.Analysis.State switch
        {
            Measurement.Silent => Text.Silent,
            Measurement.TooShort => Text.TooShort,
            _ => $"{clip.Analysis.Lufs:F1} LUFS"
        };
        return $"{clip.Seconds:F2} s   ·   {level}";
    }

    public void Translate(Labels labels)
    {
        Text = labels;
        OnPropertyChanged(string.Empty);
    }

    public async Task LoadAsync(int index, string path)
    {
        Stop();
        using var request = new CancellationTokenSource();
        loading = request;
        fileError = deviceError = false;
        OnPropertyChanged(string.Empty);
        try
        {
            var clip = await Task.Run(() =>
            {
                using var input = File.OpenRead(path);
                return reader.Read(project, input, request.Token);
            });
            if (request == loading) clips[index] = clip;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (request == loading) fileError = true;
        }
        finally
        {
            if (request == loading) loading = null;
            OnPropertyChanged(string.Empty);
        }
    }

    [RelayCommand]
    public void Stop()
    {
        generation++;
        loading?.Cancel();
        loading = null;
        player.Stop();
        playing = -1;
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task PlayAsync(string slot)
    {
        int index = slot == "1" ? 0 : 1;
        if (Busy || clips[index] is not { } clip) return;
        int ticket = ++generation;
        playing = index;
        deviceError = fileError = false;
        OnPropertyChanged(string.Empty);
        try
        {
            var take = Playback.Original(clip);
            if (Match && CanMatch)
            {
                var pair = Playback.Match(First!, Second!);
                take = index == 0 ? pair.First : pair.Second;
            }
            await player.PlayAsync(take, Repeat);
        }
        catch (OperationCanceledException) { }
        catch (AudioDeviceException) { if (ticket == generation) deviceError = true; }
        catch (InvalidDataException) { if (ticket == generation) fileError = true; }
        finally
        {
            if (ticket == generation) playing = -1;
            OnPropertyChanged(string.Empty);
        }
    }
}
