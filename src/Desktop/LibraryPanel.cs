using System.Runtime.CompilerServices;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using TVS.Core;

[assembly: InternalsVisibleTo("TVS.Tests")]

namespace TVS.Desktop;

public sealed record ProfileOption(Guid? Id, string Name);
public sealed record LanguageSummary(string Language, int Count, string Status);
public sealed record ScriptLine(string Key, string Text, string Version, string Direction, string Audio,
    IRelayCommand? Edit, string EditLabel)
{
    public bool CanEdit => Edit is not null;
    public string EditName => $"{EditLabel} · {Key}";
}
public sealed record ImportLine(string Key, string Text, string Action, string Audio, string Problem)
{
    public bool HasProblem => Problem.Length > 0;
    public bool HasAudio => Audio.Length > 0;
}

public sealed partial class Shell
{
    private VoiceProfile[] profiles = [];
    private ScriptLibrary scriptLibrary = new([], 0);
    private Guid? assignedProfile;
    private ImportPreview? importPreview;
    private CancellationTokenSource? importCancellation;
    private ImportProblem? importError;
    private bool importSaved;
    private bool originalsVerified;
    private bool importCancelled;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(Cast))] private string castSearch = "";
    [ObservableProperty] private string profileName = "";
    [ObservableProperty] private ProfileOption? selectedProfile;
    [ObservableProperty] private Bitmap? portrait;
    [ObservableProperty] private bool portraitError;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanCommitImport)), NotifyPropertyChangedFor(nameof(CanOpenImport))]
    private bool importBusy;

    public ProfileOption[] ProfileOptions { get; private set; } = [];
    public bool HasCharacter => current?.LastCharacter.HasValue == true;
    public string CharacterName => current?.Characters.FirstOrDefault(c => c.Id == current.LastCharacter)?.Name ?? "";
    public string AssignedProfileName => profiles.FirstOrDefault(p => p.Id == assignedProfile)?.Name ?? Text.NoProfile;
    public bool HasVersions => CharacterScripts.Any();
    public bool HasPortrait => Portrait is not null;
    public bool CanCommitImport => !ImportBusy && importPreview?.CanCommit == true;
    public bool CanOpenImport => HasCharacter && !ImportBusy && Editor is null;
    public bool HasImport => importPreview is not null && !ImportBusy;
    public bool HasScripts => ScriptLines.Any();
    private string ImportFile { get; set; } = "";
    public string ImportSummary => $"{ImportFile} · {Text.ImportRows(importPreview?.Rows.Length ?? 0)}";
    public bool HasMediaNotice => scriptLibrary.UntrackedOriginals > 0;
    public bool HasImportNotice => ImportNotice.Length > 0;
    public bool CanVerifyOriginals => !ImportBusy && !HasImport && HasCharacter;
    public string MediaNotice => scriptLibrary.UntrackedOriginals > 0
        ? Text.Untracked(scriptLibrary.UntrackedOriginals) : "";
    public string ImportNotice => importError is { } problem ? Text.Problem(problem)
        : ImportBusy ? Text.Checking
        : importSaved ? Text.ImportSaved
        : importCancelled ? Text.ImportCancelled
        : originalsVerified ? Text.VerifiedOriginals(
            scriptLibrary.Entries.Sum(entry => entry.Takes.Count(take => take.State == MediaState.Verified)),
            scriptLibrary.Entries.Sum(entry => entry.Takes.Length))
        : "";

    private IEnumerable<ScriptEntry> CharacterScripts =>
        scriptLibrary.Entries.Where(row => row.CharacterId == current?.LastCharacter);

    public IEnumerable<LanguageSummary> LanguageSummaries => CharacterScripts
        .DistinctBy(row => row.Key)
        .GroupBy(row => row.Key.Language, StringComparer.OrdinalIgnoreCase)
        .Select(group => new LanguageSummary(group.Key.ToUpperInvariant(), group.Count(),
            string.Join(" · ", group.Select(row => Text.ScriptStatus(row.Revision.Status)).Distinct())))
        .OrderBy(row => row.Language);

    public IEnumerable<ScriptLine> ScriptLines
    {
        get
        {
            if (Comparing) return [];
            string? language = current?.Languages.FirstOrDefault(l => l.Id == current.LastLanguage)?.Tag;
            var seen = new HashSet<ScriptKey>();
            return CharacterScripts.Where(row => string.Equals(row.Key.Language, language, StringComparison.OrdinalIgnoreCase))
                .Select(row => new ScriptLine(KeyLabel(row.Key), row.Revision.Text,
                    $"v{row.Revision.Number} · {Text.ScriptStatus(row.Revision.Status)}", row.Revision.Direction,
                    row.Takes.Length == 0 ? Text.NoRecording : string.Join(" · ", row.Takes.Select(t =>
                        $"Take {t.Number} · {Text.Media(t.State)} · {WaveLabel(t.Metadata)}")),
                    CanEditDialogs && seen.Add(row.Key) ? EditDialogAction(row.Key) : null, Text.EditDialog))
                .Concat(MissingDialogLines).ToArray();
        }
    }

    public IEnumerable<ImportLine> ImportLines => importPreview?.Rows.Select(row =>
        new ImportLine($"{row.Number} · {KeyLabel(row.Source.Key)}", row.Source.Text,
            row.Text is { } state ? $"{Text.ImportChange(state)} · {Text.ScriptStatus(row.Source.Status)}" : "",
            row.Wave is { } wave ? $"{Text.AudioChange(row.Audio)} · {WaveLabel(wave)}" : row.Source.Wav ?? "",
            row.Problem is { } problem ? Text.Problem(problem) : "")) ?? [];

    private static string KeyLabel(ScriptKey key) => key.Variant == "default"
        ? $"{key.GameKey} · {key.Language.ToUpperInvariant()}"
        : $"{key.GameKey} · {key.Variant} · {key.Language.ToUpperInvariant()}";

    private string WaveLabel(WaveMetadata wave) =>
        $"{(double)wave.Frames / wave.SampleRate:0.00} s · {wave.SampleRate} Hz · {wave.BitDepth} bit · {Text.Channels(wave.Channels)}";

    private void ReloadLibrary()
    {
        var old = Portrait;
        Portrait = null;
        old?.Dispose();
        PortraitError = false;
        assignedProfile = null;
        profiles = [];
        scriptLibrary = new([], 0);
        ProfileName = "";
        SelectedProfile = null;
        ClearImport();

        if (current is { LastCharacter: Guid character } project)
        {
            var (details, choices) = studio.CharacterLibrary(project.Id, character);
            assignedProfile = details.ProfileId;
            profiles = choices;
            scriptLibrary = studio.ReadScripts(project.Id);
            if (details.Portrait is { } bytes)
            {
                try { Portrait = DecodePortrait(bytes); }
                catch (Exception ex) when (ex is InvalidDataException or ArgumentException or IOException)
                {
                    PortraitError = true;
                }
            }
        }
        RefreshProfileMenu();
    }

    private void RefreshProfileMenu()
    {
        Guid? selected = SelectedProfile?.Id ?? assignedProfile;
        ProfileOptions = [new(null, Text.NoProfile), .. profiles.Select(p => new ProfileOption(p.Id, p.Name))];
        OnPropertyChanged(nameof(ProfileOptions));
        SelectedProfile = ProfileOptions.FirstOrDefault(p => p.Id == selected) ?? ProfileOptions[0];
    }

    [RelayCommand]
    private void AssignVoice() => Run(() =>
    {
        if (current?.LastCharacter is not Guid character || SelectedProfile is not { } choice) return;
        studio.AssignProfile(current.Id, character, choice.Id);
        assignedProfile = choice.Id;
    });

    [RelayCommand]
    private void CreateVoice() => Run(() =>
    {
        if (current?.LastCharacter is not Guid character) return;
        studio.CreateAndAssignProfile(current.Id, character, ProfileName);
        SelectedProfile = null;
        ReloadLibrary();
    });

    [RelayCommand]
    private void RemovePortrait() => UpdatePortrait(null);

    internal void LoadPortrait(string path)
    {
        try
        {
            using var input = File.OpenRead(path);
            if (input.Length is <= 0 or > 2097152) throw new InvalidDataException();
            byte[] bytes = new byte[input.Length];
            input.ReadExactly(bytes);
            using var decoded = DecodePortrait(bytes);
            UpdatePortrait(bytes);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            PortraitError = true;
        }
    }

    private void UpdatePortrait(byte[]? bytes) => Run(() =>
    {
        if (current?.LastCharacter is not Guid character) return;
        studio.SavePortrait(current.Id, character, bytes);
        ReloadLibrary();
    });

    private static Bitmap DecodePortrait(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, false);
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png) ||
            codec.Info.Width is < 1 or > 4096 || codec.Info.Height is < 1 or > 4096)
            throw new InvalidDataException();
        return new Bitmap(input);
    }

    internal Task LoadImportAsync(string path)
    {
        if (!CanOpenImport || current?.LastCharacter is not Guid character) return Task.CompletedTask;
        var project = current.Id;
        ClearImport();
        ImportFile = Path.GetFileName(path);
        return RunImportAsync(async token =>
            importPreview = await Task.Run(() => studio.PreviewImport(project, character, path, token), token));
    }

    [RelayCommand]
    private Task CommitImport() => importPreview is { CanCommit: true } preview
        ? RunImportAsync(async token =>
        {
            await Task.Run(() => studio.Import(preview, token), token);
            ClearImport();
            importSaved = true;
            current = studio.Resume(preview.ProjectId);
            scriptLibrary = studio.ReadScripts(preview.ProjectId);
        }) : Task.CompletedTask;

    [RelayCommand]
    private void CancelImport()
    {
        if (ImportBusy) importCancellation?.Cancel();
        else ClearImport();
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private Task VerifyOriginals() => CanVerifyOriginals && current is { } project
        ? RunImportAsync(async token =>
        {
            scriptLibrary = await Task.Run(() => studio.ReadScripts(project.Id, verifyMedia: true, token: token), token);
            originalsVerified = true;
        })
        : Task.CompletedTask;

    private async Task RunImportAsync(Func<CancellationToken, Task> work)
    {
        if (ImportBusy) return;
        using var cancellation = new CancellationTokenSource();
        importCancellation = cancellation;
        ImportBusy = true;
        importError = null;
        importCancelled = false;
        importSaved = false;
        originalsVerified = false;
        OnPropertyChanged(string.Empty);
        try { await work(cancellation.Token); }
        catch (OperationCanceledException)
        {
            importCancelled = true;
        }
        catch (ImportException ex) { importError = ex.Problem; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            importError = ImportProblem.StorageFailure;
        }
        finally
        {
            importCancellation = null;
            ImportBusy = false;
            OnPropertyChanged(string.Empty);
        }
    }

    private void ClearImport()
    {
        importPreview = null;
        importError = null;
        importSaved = false;
        originalsVerified = false;
        importCancelled = false;
        ImportFile = "";
    }

    internal void CloseLibrary()
    {
        Editor?.Stop();
        CloseComparison();
        importCancellation?.Cancel();
        Portrait?.Dispose();
    }
}
