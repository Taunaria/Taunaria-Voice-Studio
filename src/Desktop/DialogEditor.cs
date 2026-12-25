using System.Globalization;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TVS.Application;
using TVS.Core;

namespace TVS.Desktop;

public sealed record EditorHistoryItem(Guid Id, string Label);

public sealed partial class DialogEditor : ObservableObject
{
    private readonly Studio studio;
    private readonly ILocalSpeech speech;
    private readonly IModelDirectionCapabilities capabilities;
    private readonly Guid project;
    private readonly Guid character;
    private readonly Action updated;
    private DialogEditorState state;
    private CancellationTokenSource? preview;
    private Notice notice;

    private enum Notice { None, Saved, Restored, Invalid, Storage, MissingVoice, SpeechError, FinishDraft }

    public DialogEditor(Studio studio, ILocalSpeech speech, IModelDirectionCapabilities capabilities,
        Guid project, Guid character, ScriptKey key, Labels labels, Action updated)
    {
        (this.studio, this.speech, this.capabilities, this.project, this.character, Key, Text, this.updated) =
            (studio, speech, capabilities, project, character, key, labels, updated);
        state = studio.ReadDialog(project, character, key);
        LoadFields();
    }

    public Labels Text { get; private set; }
    public ScriptKey Key { get; }
    public string Title => $"{Key.GameKey} · {Key.Variant} · {Key.Language.ToUpperInvariant()}";
    public bool MissingTranslation => state.Current is null;
    public bool CanPreview => !string.IsNullOrWhiteSpace(Script);
    public bool Playing => preview is not null;
    public string Version => state.Current is { } current
        ? $"v{current.Script.Number} · {Text.LexiconVersion} {current.Lexicon.Version}" : Text.MissingTranslation;
    public bool RequiresApproval => state.Current?.RequiresApproval == true;
    public bool CanRestore => SelectedHistory is { } selected && selected.Id != state.Current?.Script.Id;
    public EditorHistoryItem[] History => state.History.Select(r =>
        new EditorHistoryItem(r.Script.Id, $"v{r.Script.Number} · {Text.LexiconVersion} {r.Lexicon.Version}")).ToArray();

    public string Status => notice switch
    {
        Notice.Saved => Text.EditorSaved,
        Notice.Restored => Text.EditorRestored,
        Notice.Invalid => Text.EditorInvalid,
        Notice.Storage => Text.EditorStorage,
        Notice.MissingVoice => Text.EditorVoiceMissing,
        Notice.SpeechError => Text.EditorSpeechError,
        Notice.FinishDraft => Text.EditorFinishDraft,
        _ => Playing ? Text.EditorSpeaking : ""
    };

    public bool HasStatus => Status.Length > 0;
    public bool HasChanges => Script != (state.Current?.Script.Text ?? "") ||
        Notes != BaselineDirection.Notes || Emotion != BaselineDirection.Emotion ||
        Emphasis != BaselineDirection.Emphasis || Tempo != Format(BaselineDirection.TempoPercent) ||
        PauseAfter != Format(BaselineDirection.PauseAfter) ||
        PauseMilliseconds != Format(BaselineDirection.PauseMilliseconds) || LexiconText != FormatLexicon(BaselineLexicon);
    private Direction BaselineDirection => state.Current?.Direction ?? new("");
    private Lexicon BaselineLexicon => state.Current?.Lexicon ?? state.LatestLexicon;

    public string Goals
    {
        get
        {
            var direction = new Direction(Notes, Emotion, Emphasis,
                int.TryParse(Tempo, out int tempoValue) ? tempoValue : 0, 0,
                int.TryParse(PauseMilliseconds, out int pauseValue) ? pauseValue : -1);
            var supported = capabilities.Supported(ModelId.Trim(), Key.Language, direction);
            var goals = new List<string>();
            if (!supported.HasFlag(DirectionFeatures.Emotion) && Emotion.Length > 0) goals.Add(Text.EditorEmotion);
            if (!supported.HasFlag(DirectionFeatures.Emphasis) && Emphasis.Length > 0) goals.Add(Text.EditorEmphasis);
            if (!supported.HasFlag(DirectionFeatures.Tempo) && Tempo != "100") goals.Add(Text.EditorTempo);
            if (!supported.HasFlag(DirectionFeatures.Pause) && PauseMilliseconds != "0") goals.Add(Text.EditorPauseMs);
            if (!supported.HasFlag(DirectionFeatures.Lexicon) && LexiconText.Length > 0) goals.Add(Text.EditorLexicon);
            if (!supported.HasFlag(DirectionFeatures.Notes) && Notes.Length > 0) goals.Add(Text.EditorNotes);
            return goals.Count == 0 ? "" : $"{Text.EditorGoal} · {string.Join(" · ", goals)}";
        }
    }

    public bool HasGoals => Goals.Length > 0;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanPreview))] private string script = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Goals)), NotifyPropertyChangedFor(nameof(HasGoals))]
    private string notes = "", emotion = "", emphasis = "", tempo = "100", pauseMilliseconds = "0", lexiconText = "", modelId = "";
    [ObservableProperty] private string pauseAfter = "0";
    [ObservableProperty] private int caret;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanRestore))] private EditorHistoryItem? selectedHistory;

    private static string Format(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string FormatLexicon(Lexicon lexicon) =>
        string.Join('\n', lexicon.Entries.Select(entry => $"{entry.Term} = {entry.Spoken}"));

    private void LoadFields()
    {
        Script = state.Current?.Script.Text ?? "";
        var direction = BaselineDirection;
        Notes = direction.Notes;
        Emotion = direction.Emotion;
        Emphasis = direction.Emphasis;
        Tempo = Format(direction.TempoPercent);
        PauseAfter = Format(direction.PauseAfter);
        PauseMilliseconds = Format(direction.PauseMilliseconds);
        LexiconText = FormatLexicon(BaselineLexicon);
        SelectedHistory = null;
        OnPropertyChanged(string.Empty);
    }

    private DialogDraft GetDraft()
    {
        static int ReadNumber(string value) =>
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                ? number : throw new ArgumentException();
        var entries = new List<Pronunciation>();
        foreach (var line in LexiconText.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            int separator = line.IndexOf('=');
            if (separator <= 0) throw new ArgumentException();
            entries.Add(new(line[..separator].Trim(), line[(separator + 1)..].Trim()));
        }
        return new(Script, new(Notes, Emotion, Emphasis, ReadNumber(Tempo), ReadNumber(PauseAfter),
            ReadNumber(PauseMilliseconds)), [.. entries]);
    }

    [RelayCommand]
    private void SetPause() => PauseAfter = Format(Caret);

    [RelayCommand]
    private void Save() => Edit(() => studio.SaveDialog(project, character, Key, state.Current?.Script.Id,
        state.LatestLexicon.Version, GetDraft()), Notice.Saved);

    [RelayCommand]
    private void Discard()
    {
        Stop();
        notice = Notice.None;
        LoadFields();
    }

    [RelayCommand]
    private void Restore()
    {
        if (state.Current is not { } current || SelectedHistory is not { } history || !CanRestore) return;
        if (HasChanges)
        {
            SetNotice(Notice.FinishDraft);
            return;
        }
        Edit(() => studio.RestoreDialog(project, character, Key, current.Script.Id, history.Id), Notice.Restored);
    }

    private void Edit(Func<DialogEditorState> save, Notice success)
    {
        Stop();
        try
        {
            state = save();
            LoadFields();
            updated();
            SetNotice(success);
        }
        catch (ArgumentException) { SetNotice(Notice.Invalid); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            SetNotice(Notice.Storage);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task PlayAsync()
    {
        if (!CanPreview) return;
        Stop();
        using var request = new CancellationTokenSource();
        preview = request;
        SetNotice(Notice.None);
        try
        {
            var draft = GetDraft();
            var phrases = DialogEditing.PrepareSpeech(draft);
            if (!await speech.SpeakAsync(Key.Language, phrases, draft.Direction.TempoPercent,
                    draft.Direction.PauseMilliseconds, request.Token) && preview == request)
                SetNotice(Notice.MissingVoice);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            if (preview == request) SetNotice(Notice.Invalid);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            if (preview == request) SetNotice(Notice.SpeechError);
        }
        finally
        {
            if (preview == request)
            {
                preview = null;
                RefreshPlayback();
            }
        }
    }

    [RelayCommand]
    public void Stop()
    {
        var request = preview;
        preview = null;
        request?.Cancel();
        RefreshPlayback();
    }

    private void SetNotice(Notice value)
    {
        notice = value;
        RefreshPlayback();
    }

    private void RefreshPlayback()
    {
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(HasStatus));
        OnPropertyChanged(nameof(Playing));
    }

    internal bool TryLeave()
    {
        Stop();
        if (!HasChanges) return true;
        SetNotice(Notice.FinishDraft);
        return false;
    }

    internal void Translate(Labels labels)
    {
        Text = labels;
        SelectedHistory = null;
        OnPropertyChanged(string.Empty);
    }
}
