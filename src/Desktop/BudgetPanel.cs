using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TVS.Application;
using TVS.Core;

namespace TVS.Desktop;

public sealed partial record Labels
{
    public string Budget => German ? "Budget & Kosten" : "Budget & costs";
}

public sealed partial class BudgetPanel : ObservableObject
{
    private readonly Studio studio;
    private readonly Project project;
    private readonly string language;
    private readonly string character;
    private readonly ScriptEntry[] scripts;
    private BudgetState state;
    private bool german;
    private bool dirty;
    private BudgetBlock? error;
    private bool failed;
    private Guid? displayedVersion;
    private Guid attempt = Guid.NewGuid();

    public BudgetPanel(Studio studio, Project project, bool german)
    {
        this.studio = studio;
        this.project = project;
        this.german = german;
        language = project.Languages.Single(l => l.Id == project.LastLanguage).Tag;
        character = project.Characters.SingleOrDefault(c => c.Id == project.LastCharacter)?.Name ?? "";
        scripts = Latest();
        state = studio.Costs.ReadBudget(project.Id, BillingMode.Simulation);
        var plan = state.Plan;
        displayedVersion = plan?.Version;
        var rate = plan?.Rates.FirstOrDefault(r => r.Kind == ChargeKind.Take);
        model = rate?.Model ?? "";
        price = Number(rate?.PerThousand);
        limit = Number(plan?.Limit);
        takes = (plan?.Takes ?? 1).ToString();
        preview = (plan?.PreviewCharacters ?? 0).ToString();
        all = plan?.AllLanguages ?? false;
        dirty = plan is null;
    }

    private ScriptEntry[] Latest() => studio.ReadScripts(project.Id).Entries
        .Where(e => e.CharacterId == project.LastCharacter)
        .GroupBy(e => e.Key).Select(g => g.MaxBy(e => e.Revision.Number)!).ToArray();

    public void Translate(bool de)
    {
        german = de;
        bool wasDirty = dirty;
        Price = Localize(Price);
        Limit = Localize(Limit);
        dirty = wasDirty;
        OnPropertyChanged(string.Empty);
    }

    private string Localize(string s) => german ? s.Replace('.', ',') : s.Replace(',', '.');
    private string Number(decimal? n) => n is null ? "" : Localize(n.Value.ToString("0.############################", CultureInfo.InvariantCulture));
    private string Money(decimal? n) => n is null ? "—" : Number(n) + " USD";
    private string T(string de, string en) => german ? de : en;

    [ObservableProperty] private string model;
    [ObservableProperty] private string price;
    [ObservableProperty] private string limit;
    [ObservableProperty] private string takes;
    [ObservableProperty] private string preview;
    [ObservableProperty] private bool all;
    [ObservableProperty] private string testCharacters = "";
    [ObservableProperty] private bool provider;

    public bool Simulation => !Provider;
    private BillingMode Mode => Provider ? BillingMode.Provider : BillingMode.Simulation;
    public string Heading => Provider ? "ElevenLabs  ·  " + HistoryLabel
        : $"ElevenLabs  ·  {character}  ·  {(All ? T("Alle Sprachen", "All languages") : language.ToUpperInvariant())}";
    public string Source => T("Anbieterhistorie anzeigen", "Show provider history");
    public string Banner => Provider ? T("Nur gespeicherte Daten · offline", "Saved data only · offline")
        : T("Simulation · keine Bestellung", "Simulation · no purchase");
    public string ModelLabel => T("Testmodell", "Test model");
    public string PriceLabel => T("USD / 1.000 Zeichen", "USD / 1,000 characters");
    public string LimitLabel => T("Projektlimit · USD", "Project limit · USD");
    public string TakesLabel => T("Takes je Zeile", "Takes per line");
    public string PreviewLabel => T("Vorschau · Zeichen", "Preview · characters");
    public string AllLabel => T("Alle Sprachfassungen", "All languages");
    public string SaveLabel => T("Plan speichern", "Save plan");
    public string SimulateLabel => T("Kosten simulieren", "Simulate costs");
    public string StartLabel => T("Produktion starten", "Start production");
    public string QuotaLabel => T("Restkontingent", "Quota remaining");
    public string ResetLabel => T("Testbestand setzen", "Set test balance");
    public string TestHint => T("Zeichen · alle Projekte", "Characters · all projects");
    public string ProjectLabel => T("Projekt · verfügbar", "Project · available");
    public string PaidLabel => T("Projekt · gebucht", "Project · charged");
    public string ReservedLabel => T("Reserviert", "Reserved");
    public string EstimateLabel => T("Kostenschätzung", "Cost estimate");
    public string HistoryLabel => T("Kostenhistorie", "Cost history");
    public string Paid => Money(state.Paid);
    public string Reserved => Money(state.Reserved);
    public string Available => Money(state.Available);
    public string Figure => $"{character}  ·  {Money(state.PaidFor(project.LastCharacter ?? Guid.Empty))}";
    public string Balance => state.Quota is { Used: long used, Limit: long max }
        ? $"{max - used} {T("Zeichen", "characters")}" : T("Unbekannt", "Unknown");
    public string Timestamp => state.Quota is { } q
        ? $"{q.RetrievedAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC  ·  " +
          $"{T("Verbraucht", "Used")} {q.Used?.ToString() ?? "—"} / {q.Limit?.ToString() ?? "—"}" : "—";

    public IEnumerable<string> History => state.Orders.Select(o =>
    {
        string name = project.Characters.FirstOrDefault(c => c.Id == o.Character)?.Name ?? "—";
        string amount = o.Actual is { Rejected: true } ? T("Abgewiesen · ohne Kosten", "Rejected · no charge")
            : o.Actual is { } a ? $"{Money(a.Usd)} · {a.Characters} {T("Zeichen","characters")}"
            : T("Abrechnung offen", "Charge pending");
        var languages = string.Join("/", o.Lines.Select(l => l.Language.ToUpperInvariant()).Where(s => s != "").Distinct());
        return $"{o.Created.UtcDateTime:yyyy-MM-dd HH:mm} UTC   ·   {name}   ·   {languages}   ·   {o.Lines[0].Model}   ·   {amount}\n" +
            $"{EstimateLabel} {Money(o.Estimate.Usd)}   ·   {T("Tarif","Rate")} {o.Version.ToString()[..8]}   ·   {o.Id}";
    }).DefaultIfEmpty(T("Noch keine Buchungen", "No charges yet"));

    private static decimal? Amount(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        if (!decimal.TryParse(input.Replace(',', '.'), NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture, out var value) || value > 1_000_000_000m || decimal.Round(value, 12) != value)
            throw new BudgetException(BudgetBlock.Invalid);
        return value;
    }

    private BudgetPlan Draft()
    {
        if (!int.TryParse(Takes, out int n) || n is < 1 or > 1000 ||
            !int.TryParse(Preview, out int p) || p is < 0 or > 1000000)
            throw new BudgetException(BudgetBlock.Invalid);
        var rate = Amount(Price);
        var now = DateTimeOffset.UtcNow;
        return new(Guid.NewGuid(), Amount(Limit), now, now.AddDays(1),
            rate.HasValue && Model.Trim().Length > 0
                ? [new(Model.Trim(), ChargeKind.Take, rate.Value), new(Model.Trim(), ChargeKind.Preview, rate.Value)]
                : [], n, All, p);
    }

    private Usage[] Lines(BudgetPlan plan)
    {
        if (project.LastCharacter is null) return [];
        var lines = scripts.Where(e => All || e.Key.Language == language).Select(e => new Usage(
            Model.Trim(), ChargeKind.Take, e.Revision.Text.EnumerateRunes().Count(), e.Key.Language,
            e.Revision.Id, plan.Takes)).ToList();
        if (plan.PreviewCharacters > 0)
            lines.Add(new(Model.Trim(), ChargeKind.Preview, plan.PreviewCharacters, language));
        return [.. lines];
    }

    private (string Detail, decimal? Price, BudgetBlock? Block) Quote()
    {
        string detail = "";
        Estimate? estimate = null;
        try
        {
            var plan = dirty ? Draft() : state.Plan!;
            var lines = Lines(plan);
            detail = $"{lines.Where(l => l.Kind == ChargeKind.Take).Sum(l => (long)l.Count)} Takes  ·  " +
                $"{lines.Sum(l => (long)l.Count * l.Characters)} {T("Zeichen", "characters")}";
            estimate = BudgetState.Price(plan, lines, DateTimeOffset.UtcNow);
            (state with { Plan = plan }).Check(lines, DateTimeOffset.UtcNow);
            return (detail, estimate.Usd, null);
        }
        catch (BudgetException e) { return (detail, estimate?.Usd, e.Reason); }
    }

    public string Detail => Provider ? "" : Quote().Detail;
    public string Total => Provider ? "" : Money(Quote().Price);
    public bool CanSimulate => Simulation && !failed && !dirty && Quote().Block is null;
    public string Notice => failed ? T("Kostenbuch nicht verfügbar", "Cost ledger unavailable")
        : Provider ? (state.Pending ? T("Abrechnung offen", "Charge pending") : Banner)
        : (error ?? Quote().Block) switch
        {
            BudgetBlock.Empty => T("Figur und Dialoge auswählen", "Select a character and scripts"),
            BudgetBlock.MissingPrice => T("Modell oder Preis fehlt", "Model or rate missing"),
            BudgetBlock.NoLimit => T("Budget nicht freigegeben", "No budget set"),
            BudgetBlock.Expired => T("Tarif oder Kontingent veraltet", "Rate or quota expired"),
            BudgetBlock.NoQuota => T("Testbestand fehlt", "Set the test balance"),
            BudgetBlock.QuotaExceeded => T("Zeichen reichen nicht aus", "Insufficient characters"),
            BudgetBlock.BudgetExceeded => T("Projektlimit überschritten", "Over project limit"),
            BudgetBlock.Changed or BudgetBlock.Duplicate => T("Budget neu öffnen", "Reopen budget"),
            BudgetBlock.Invalid => T("Zahlen prüfen", "Check numbers"),
            BudgetBlock.Unresolved => T("Abrechnung offen", "Charge pending"),
            _ => dirty ? T("Plan noch nicht gespeichert", "Unsaved plan") : T("Plan gespeichert", "Plan saved")
        };

    protected override void OnPropertyChanged(System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Model) or nameof(Price) or nameof(Limit) or nameof(Takes) or nameof(All) or nameof(Preview))
        {
            dirty = true;
            error = null;
            OnPropertyChanged(string.Empty);
        }
    }

    partial void OnProviderChanged(bool value) => Execute(() => { });

    private void Execute(Action action)
    {
        error = null;
        failed = false;
        try
        {
            try { action(); }
            catch (BudgetException ex) { error = ex.Reason; }
            state = studio.Costs.ReadBudget(project.Id, Mode);
            if (Simulation && state.Plan?.Version != displayedVersion)
            {
                dirty = true;
                error = BudgetBlock.Changed;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            failed = true;
            state = new(null, null, [], true);
            dirty = true;
        }
        OnPropertyChanged(string.Empty);
    }

    [RelayCommand]
    private void Save() => Execute(() =>
    {
        if (Provider) return;
        var plan = Draft();
        studio.Costs.SaveBudget(project.Id, Mode, plan, displayedVersion);
        displayedVersion = plan.Version;
        dirty = false;
    });

    [RelayCommand]
    private void SetQuota() => Execute(() =>
    {
        if (Provider) return;
        if (!long.TryParse(TestCharacters, out var n)) throw new BudgetException(BudgetBlock.Invalid);
        studio.Costs.SetTestQuota(n);
        TestCharacters = "";
    });

    [RelayCommand]
    private void Simulate() => Execute(() =>
    {
        if (Provider || dirty || state.Plan is not { } plan || project.LastCharacter is not Guid selected) return;
        if (!Latest().Select(s => s.Revision.Id).SequenceEqual(scripts.Select(s => s.Revision.Id)))
            throw new BudgetException(BudgetBlock.Changed);
        studio.Costs.Simulate(project.Id, selected, plan.Version, attempt, Lines(plan));
        attempt = Guid.NewGuid();
    });
}
