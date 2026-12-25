using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TVS.Application;
using TVS.Core;

namespace TVS.Desktop;

public sealed record Card(string Name, string Info, string Languages, string Resume, ICommand Open);
public sealed record CastRow(string Name, string Action, bool Active, ICommand Pick);
public sealed record LocaleRow(string Tag, string AccessibleName, bool Active, ICommand Pick);

public sealed partial class Shell : ObservableObject
{
    private readonly Studio studio;
    private readonly WaveReader reader;
    private readonly IAudioPlayer player;
    private Project[] projects = [];
    private Guid[] unavailable = [];
    private Project? current;
    private string page = "projects";
    private bool failed;

    [ObservableProperty] private string draft = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanAdd))] private bool editing;

    public Shell(Studio studio, WaveReader reader, IAudioPlayer player, ILocalSpeech? dialogSpeech = null,
        IModelDirectionCapabilities? dialogCapabilities = null)
    {
        this.studio = studio;
        this.reader = reader;
        this.player = player;
        this.dialogSpeech = dialogSpeech ?? new SystemSpeech();
        this.dialogCapabilities = dialogCapabilities ?? new TVS.ElevenLabs.ElevenLabsDirectionCapabilities();
        Run(() =>
        {
            Text = new(studio.UiLanguage == "de");
            Browse();
        });
    }

    public Labels Text { get; private set; } = new(false);
    public bool German => Text.German;
    public bool InCatalog => page == "projects";
    public bool InCast => page == "characters";
    public bool InSettings => page == "settings";
    public bool InVoices => page == "voices";
    public bool InDialogs => page == "dialogs";
    public bool InBudget => page == "budget";
    public BudgetPanel? Costs { get; private set; }
    public bool InReview => page == "review";
    public bool HasProject => current != null;
    public bool Empty => projects.Length == 0 && unavailable.Length == 0;
    public bool NoCast => current?.Characters.Length == 0;
    public string Header => current?.Name ?? Text.Projects;
    public string Title => page switch
    {
        "characters" => Text.Library, "settings" => Text.Settings, "dialogs" => Text.Dialogs,
        "voices" => Text.Voices, "review" => Text.Review, "budget" => Text.Budget, _ => Text.Projects
    };
    public string AddLabel => InCatalog ? Text.NewProject : Text.NewCharacter;
    public string Placeholder => InCatalog ? Text.Name : Text.CharacterName;
    public bool CanAdd => (InCatalog || InCast) && !Editing;
    public bool Other => !InCatalog && !InCast && !InVoices && !InDialogs && !InBudget;
    public AudioPreview? Preview { get; private set; }
    public string Explanation => InSettings ? Text.Hint : Text.Later;
    public string Warning => failed ? Text.Error : InCatalog && unavailable.Length > 0
        ? $"{Text.Unavailable} ({string.Join(", ", unavailable)})" : "";
    public bool HasWarning => Warning.Length > 0;

    public IEnumerable<Card> Cards => projects.Select(p => new Card(p.Name,
        Text.Counts(p.Characters.Length, p.DialogCount),
        string.Join(" / ", p.Languages.Select(l => l.Tag.ToUpperInvariant())), Text.Resume,
        new RelayCommand(() => Run(() => Open(studio.Resume(p.Id))))));

    public IEnumerable<CastRow> Cast => current?.Characters
        .Where(c => c.Name.Contains(CastSearch, StringComparison.CurrentCultureIgnoreCase))
        .Select(c => new CastRow(current.Characters.Count(other => other.Name == c.Name) > 1
                ? $"{c.Name} · {c.Id.ToString()[..8]}" : c.Name, c.Id == current.LastCharacter ? Text.Selected : Text.Select,
            c.Id == current.LastCharacter, new RelayCommand(() => Select(c.Id, current.LastLanguage!.Value)))) ?? [];

    public IEnumerable<LocaleRow> Languages => current?.Languages.Select(l =>
        new LocaleRow(l.Tag.ToUpperInvariant(), $"{Text.Language} · {l.Tag.ToUpperInvariant()}", l.Id == current.LastLanguage,
            new RelayCommand(() => Select(current.LastCharacter, l.Id)))) ?? [];

    private void Select(Guid? character, Guid language) =>
        Run(() =>
        {
            if (!TryCloseEditor()) return;
            bool changedCharacter = character != current!.LastCharacter;
            current = studio.Select(current.Id, character, language);
            if (changedCharacter) ReloadLibrary();
            if (InDialogs && Comparing) OpenComparison();
        });

    private void Browse()
    {
        (projects, unavailable) = studio.Browse();
        page = "projects";
        current = null;
        CastSearch = "";
        ReloadLibrary();
    }

    private void Open(Project project)
    {
        current = project;
        page = "characters";
        CastSearch = "";
        ReloadLibrary();
    }

    [RelayCommand]
    private void Navigate(string target) => Run(() =>
    {
        if (ImportBusy || !TryCloseEditor()) return;
        CloseComparison();
        if (target != "voices")
        {
            Preview?.Stop();
            Preview = null;
        }
        if (target == "projects") Browse();
        else if (HasProject || target == "settings") page = target;
        Costs = null;
        if (InBudget) Costs = new(studio, current!, German);
        if (InVoices) Preview ??= new AudioPreview(current!.Id, reader, player, Text);
        if (!InDialogs) ClearImport();
        if (InDialogs && current is not null)
        {
            scriptLibrary = studio.ReadScripts(current.Id);
            OpenComparison();
        }
        Cancel();
    });

    [RelayCommand]
    private void Switch(string language) => Run(() =>
    {
        studio.UiLanguage = language;
        Text = new(language == "de");
        Costs?.Translate(German);
        Preview?.Translate(Text);
        Listening?.Translate(Text);
        Editor?.Translate(Text);
        RefreshProfileMenu();
    });

    [RelayCommand]
    private void Begin() => Run(() => Editing = true);

    [RelayCommand]
    private void Cancel()
    {
        Editing = false;
        Draft = "";
        failed = false;
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Save() => Run(() =>
    {
        if (string.IsNullOrWhiteSpace(Draft)) return;
        Open(InCatalog ? studio.Create(Draft) : studio.AddCharacter(current!.Id, Draft));
        Cancel();
    });

    private void Run(Action operation)
    {
        failed = false;
        try { operation(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            failed = true;
        }
        OnPropertyChanged(string.Empty);
    }
}
