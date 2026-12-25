using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TVS.Application;
using TVS.Core;

namespace TVS.Desktop;

public sealed record PairRow(string Name, string Detail, bool Active, ICommand Select);
public sealed partial class ScoreButton(int number, string name, bool chosen, bool completed, ICommand set) : ObservableObject
{
    public int Number { get; } = number;
    public string Name { get; } = name;
    public ICommand Set { get; } = set;
    public bool Editable { get; } = !completed;
    public bool ShowResult { get; } = completed && chosen;
    [ObservableProperty] private bool selected = chosen;
}
public sealed record ScoreRow(string Label, ScoreButton[] First, ScoreButton[] Second);

public sealed partial class Shell
{
    public ListeningPanel? Listening { get; private set; }
    public bool Comparing => Listening != null;
    public bool CanCompare => InDialogs && !HasImport && !ImportBusy && Pairs().Any();

    private IEnumerable<(TakePair Pair, ScriptEntry Entry)> Pairs()
    {
        if (current?.LastLanguage is not Guid language) yield break;
        var tag = current.Languages.Single(l => l.Id == language).Tag;
        foreach (var row in CharacterScripts.Where(e => e.Key.Language == tag))
        {
            // Stable, disjoint pairs. An appended recording never changes existing sessions.
            for (int i = 1; i < row.Takes.Length; i += 2)
                yield return (new(row.Revision.Id, row.Takes[i - 1].Number, row.Takes[i].Number), row);
        }
    }

    [RelayCommand]
    private void Compare() => Run(OpenComparison);

    private void OpenComparison()
    {
        if (!TryCloseEditor()) return;
        CloseComparison();
        if (!CanCompare || current is not { LastCharacter: Guid character, LastLanguage: Guid language }) return;
        ClearImport();
        var history = studio.History(current.Id, character, language);
        var last = history.FirstOrDefault()?.Pair;
        var pairs = Pairs().ToArray();
        Listening = new ListeningPanel(studio, player, reader, current.Id, Text, pairs,
            history.Where(h => h.Answered).Select(h => h.Pair).ToHashSet());
        Listening.Select(Math.Max(0, Array.FindIndex(pairs, p => p.Pair == last)));
    }

    [RelayCommand]
    private void Manage() => Run(CloseComparison);

    private void CloseComparison()
    {
        Listening?.Close();
        Listening = null;
    }
}

public sealed partial class ListeningPanel(Studio studio, IAudioPlayer player, WaveReader reader,
    Guid project, Labels labels, (TakePair Pair, ScriptEntry Entry)[] pairs, HashSet<TakePair> known) : ObservableObject
{
    private CancellationTokenSource? loading;
    private Playback[] audio = [];
    private TakeSource[] sources = [];
    private ListeningSession? state;
    private int selected;
    private int playing;
    private int ticket;
    private bool readError, writeError, deviceError;
    internal Task LoadingTask { get; private set; } = Task.CompletedTask;
    internal ListeningSession? State => state;
    public Labels Text { get; private set; } = labels;
    [ObservableProperty] private string response = "";
    [ObservableProperty] private bool focus;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Rows))] private string search = "";

    public IEnumerable<PairRow> Rows => pairs.Select((p, index) =>
        new PairRow(Text.Pair(index + 1), known.Contains(p.Pair) ? $"{p.Entry.Key.GameKey} · v{p.Entry.Revision.Number} · {p.Entry.Revision.Text}" : Text.Hidden,
            index == selected, new RelayCommand(() => Select(index))))
        .Where(r => (r.Name + " " + r.Detail).Contains(Search, StringComparison.CurrentCultureIgnoreCase));

    public bool Ready => state?.Answered() == true;
    public bool Completed => state?.Completed == true;
    public bool CanRate => Ready && !Completed;
    public bool CanFinish => state?.CanFinish() == true;
    public bool Active => playing != 0;
    public bool Asking => Pending != 0 && !Active;
    public bool CanConfirm => Asking && !string.IsNullOrWhiteSpace(Response);
    public bool CanPlay => !Active && Pending == 0 && audio.Length == 2;
    public bool CanPlayFirst => CanPlay && (Ready || state?.Left.Gain == null);
    public bool CanPlaySecond => CanPlay && (Ready || state?.Right.Gain == null);
    public bool CanPreferFirst => CanRate && state!.Left.Answer!.Understood;
    public bool CanPreferSecond => CanRate && state!.Right.Answer!.Understood;
    public bool FirstChosen => state?.Favorite != null && state.Favorite == state.Left.Take;
    public bool SecondChosen => state?.Favorite != null && state.Favorite == state.Right.Take;
    public AudioClip? First => audio.ElementAtOrDefault(0)?.Clip;
    public AudioClip? Second => audio.ElementAtOrDefault(1)?.Clip;
    public string FirstLength => First == null ? "" : $"{First.Seconds:F2} s";
    public string SecondLength => Second == null ? "" : $"{Second.Seconds:F2} s";
    public string Level => audio.Length == 0 ? "" : First?.Analysis.Lufs != null && Second?.Analysis.Lufs != null
        ? $"✓  {Text.Match}" : Text.NoMatch;
    private ScriptEntry Entry => pairs[selected].Entry;
    public string Heading => Ready ? Entry.Revision.Text : Text.Hidden;
    public string Direction => Ready ? Entry.Revision.Direction : Text.FirstListen;
    public string Key => Ready ? $"{Entry.Key.GameKey}  ·  {Entry.Key.Variant}  ·  v{Entry.Revision.Number}" : Text.Pair(selected + 1);
    public string Prompt => $"Take {Pending}  ·  {Text.Response}";
    public string FirstAnswer => Describe(1);
    public string SecondAnswer => Describe(2);
    public string Message => writeError ? Text.SaveError : readError ? Text.PairError :
        deviceError ? Pending != 0 ? Text.Interrupted : Text.DeviceError : loading != null ? Text.Loading : Active ? $"{Text.Playing} · Take {playing}" : "";
    public string Hint => Completed
        ? $"{Text.Revealed} · {(state!.Favorite == null ? Text.NoCandidate : $"{Text.Favorite} · Take {(FirstChosen ? 1 : 2)}")}"
        : !CanPreferFirst && !CanPreferSecond ? Text.NoCandidate : Text.RateHint;
    public string FirstSource => Source(0);
    public string SecondSource => Source(1);
    private int Pending => state?.Left is { Gain: not null, Answer: null } ? 1 :
        state?.Right is { Gain: not null, Answer: null } ? 2 : 0;

    private string Source(int index) => sources.ElementAtOrDefault(index) is { } source
        ? $"Take {index + 1}  →  {Text.Source(source.Take)} · {(source.Origin == "local" ? Text.Local : source.Origin)} · {source.Profile ?? Text.NoProfile}"
        : "";

    private string Describe(int slot)
    {
        if (state?.At(slot).Answer is not { } answer) return "";
        string label = answer.Understood ? Text.Clear : Text.Excluded;
        return Ready && answer.Response.Length > 0 ? $"{label} · {answer.Response}" : label;
    }

    public ScoreRow[] Scores { get; private set; } = [];

    private void RefreshScores() => Scores = Ready ? Text.Criteria.Select((name, i) =>
        new ScoreRow(name, Choices(1, i, name), Choices(2, i, name))).ToArray() : [];

    private ScoreButton[] Choices(int slot, int criterion, string name) =>
        Enumerable.Range(1, 5).Select(n => new ScoreButton(n, $"Take {slot} · {name} · {n}",
            state!.At(slot).Scores()[criterion] == n, Completed,
            new RelayCommand(() => Save(new Rate(slot, criterion, n))))).ToArray();

    public void Translate(Labels labels)
    {
        Text = labels;
        RefreshScores();
        OnPropertyChanged(string.Empty);
    }

    internal void Select(int index)
    {
        Close();
        selected = index;
        Response = "";
        sources = [];
        state = null;
        Scores = [];
        readError = writeError = deviceError = false;
        try
        {
            state = studio.OpenPair(project, pairs[index].Pair);
            RestoreDetails();
            LoadingTask = LoadAsync(state, Entry);
        }
        catch (Exception ex) when (StorageError(ex)) { readError = true; }
        OnPropertyChanged(string.Empty);
    }

    private void RestoreDetails()
    {
        RefreshScores();
        if (Ready) known.Add(pairs[selected].Pair);
        if (Completed) sources = studio.Reveal(project, state!.Id);
    }

    private async Task LoadAsync(ListeningSession session, ScriptEntry row)
    {
        using var request = new CancellationTokenSource();
        loading = request;
        try
        {
            var pair = await Task.Run(() =>
            {
                AudioClip Read(int number) => studio.ReadClip(project,
                    row.Takes.Single(t => t.Number == number).Metadata.Sha256, reader, request.Token);
                return Playback.Match(Read(session.Left.Take), Read(session.Right.Take));
            }, request.Token);
            if (request == loading) audio = [pair.First, pair.Second];
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception ex) when (StorageError(ex)) { if (request == loading) readError = true; }
        finally
        {
            if (request == loading) loading = null;
            OnPropertyChanged(string.Empty);
        }
    }

    private static bool StorageError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException;

    private bool Save(ReviewChange change)
    {
        if (state == null) return false;
        try
        {
            state = studio.ChangeReview(project, state, change);
            writeError = false;
            if (change is Answer)
            {
                Response = "";
                deviceError = false;
            }
            if (change is Answer or Finish) RestoreDetails();
            return true;
        }
        catch (Exception ex) when (StorageError(ex)) { writeError = true; return false; }
        finally
        {
            // Keep the focused score button alive for keyboard navigation.
            if (change is Rate rating && !writeError)
            {
                var row = Scores[rating.Criterion];
                foreach (var choice in rating.Slot == 1 ? row.First : row.Second)
                    choice.Selected = choice.Number == rating.Score;
                OnPropertyChanged(nameof(CanFinish));
                OnPropertyChanged(nameof(Message));
            }
            else OnPropertyChanged(string.Empty);
        }
    }

    [RelayCommand]
    private void ToggleFocus()
    {
        Focus = !Focus;
    }

    partial void OnResponseChanged(string value) => OnPropertyChanged(nameof(CanConfirm));

    [RelayCommand]
    private void Respond(string result)
    {
        if (Asking) Save(new Answer(Pending, result == "yes", Response));
    }

    [RelayCommand]
    private void PickFavorite(string slot) => Save(new Prefer(int.Parse(slot)));

    [RelayCommand]
    private void CompleteReview()
    {
        if (CanFinish) Save(new Finish());
    }

    [RelayCommand]
    private async Task PlayAsync(string position)
    {
        int slot = int.Parse(position);
        if (!(slot == 1 ? CanPlayFirst : CanPlaySecond)) return;
        var take = audio[slot - 1];
        int current = ++ticket;
        playing = slot;
        deviceError = false;
        try
        {
            if (!Ready && !Save(new Listen(slot, take.Gain))) return;
            OnPropertyChanged(string.Empty);
            await player.PlayAsync(take);
        }
        catch (OperationCanceledException) { }
        catch (AudioDeviceException ex) when (ex.BeforeOutput && current == ticket)
        {
            deviceError = true;
            if (!Ready) Save(new OutputUnavailable(slot));
        }
        catch (Exception ex) when (StorageError(ex)) { if (current == ticket) deviceError = true; }
        finally
        {
            if (current == ticket) playing = 0;
            OnPropertyChanged(string.Empty);
        }
    }

    [RelayCommand]
    private void Stop()
    {
        ticket++;
        if (Active) player.Stop();
        playing = 0;
        OnPropertyChanged(string.Empty);
    }

    internal void Close()
    {
        Stop();
        loading?.Cancel();
        loading = null;
        audio = [];
    }
}
