using Avalonia.Headless.XUnit;
using TVS.Application;
using TVS.Core;
using TVS.Desktop;
using TVS.Storage;
using Xunit;
using static TVS.Tests.LocalProviderServer;

namespace TVS.Tests;

public sealed class BudgetTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("tvs-costs-");
    private readonly Guid project = Guid.NewGuid(), character = Guid.NewGuid(), order = Guid.NewGuid();
    private readonly Usage[] lines = [new("test", ChargeKind.Take, 109, "de", Guid.NewGuid())];
    private readonly BudgetPlan plan = new(Guid.NewGuid(), .00872m, DateTimeOffset.UtcNow.AddDays(-1),
        DateTimeOffset.UtcNow.AddDays(1), [new("test", ChargeKind.Take, .08m)]);
    private LocalStore Store => new(root.FullName);
    private static CharacterQuota Fresh => new(1, 110, DateTimeOffset.UtcNow);
    private const BillingMode Direct = BillingMode.Provider;
    public void Dispose() => root.Delete(true);

    [Fact]
    public void ExactBoundaryAndAllFailurePathsLeaveNoReservation()
    {
        var now = DateTimeOffset.UtcNow;
        var state = new BudgetState(plan, Fresh, [], false);
        Assert.Equal(.00872m, state.Check(lines, DateTimeOffset.UtcNow).Usd);
        void Blocks(BudgetState snapshot, BudgetBlock expected) =>
            Assert.Equal(expected, Assert.Throws<BudgetException>(() =>
                snapshot.Check(lines, DateTimeOffset.UtcNow)).Reason);
        Blocks(state with { Plan = plan with { Limit = .00871m } }, BudgetBlock.BudgetExceeded);
        Blocks(state with { Plan = plan with { Limit = null } }, BudgetBlock.NoLimit);
        Blocks(state with { Plan = plan with { Rates = [] } }, BudgetBlock.MissingPrice);
        Blocks(state with { Plan = plan with { ValidUntil = now } }, BudgetBlock.Expired);
        Blocks(state with { Quota = new(0, 109, now.AddMinutes(-5)) }, BudgetBlock.Expired);
        Blocks(state with { Quota = new(0, null, now) }, BudgetBlock.NoQuota);
        Blocks(state with { Quota = new(null, 120, now) }, BudgetBlock.NoQuota);
        Blocks(state with { Quota = new(2, 110, now) }, BudgetBlock.QuotaExceeded);
        Store.SaveBudget(project, Direct, plan, null);
        Assert.Throws<BudgetException>(() => Store.Reserve(project, character, plan.Version, order, lines, new(1, 109, now)));
        Assert.Empty(Store.ReadBudget(project, Direct).Orders);
    }

    [Fact]
    public void PreviewMinimumRepeatsAndModelRatesAreSeparate()
    {
        var pricing = plan with { Rates = [.. plan.Rates, new("design", ChargeKind.Preview, .1m, .01m, .05m),
            new("voice-library", ChargeKind.SaveVoice, 0, .03m)] };
        Usage[] items = [lines[0] with { Count = 2 }, new("design", ChargeKind.Preview, 100, "en"),
            new("voice-library", ChargeKind.SaveVoice, 0, "")];
        Assert.Equal(new Estimate(318, .09744m), BudgetState.Price(pricing, items, DateTimeOffset.UtcNow));
        Assert.Throws<BudgetException>(() => BudgetState.Price(plan, items, DateTimeOffset.UtcNow));
    }

    [Fact]
    public async Task SharedAccountCannotBeReservedTwiceAcrossProjects()
    {
        var other = Guid.NewGuid();
        var second = plan with { Version = Guid.NewGuid() };
        Store.SaveBudget(project, Direct, plan, null);
        Store.SaveBudget(other, Direct, second, null);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> Try(Guid id, Guid version)
        {
            await start.Task;
            try { Store.Reserve(id, character, version, Guid.NewGuid(), lines, Fresh); return true; }
            catch (BudgetException e) when (e.Reason == BudgetBlock.Unresolved) { return false; }
        }
        var a = Try(project, plan.Version);
        var b = Try(other, second.Version);
        start.SetResult();
        Assert.Single(await Task.WhenAll(a, b), ok => ok);
        Assert.True(Store.ReadBudget(other, Direct).Pending);
    }

    [Fact]
    public void RestartReconciliationAndPriceChangesKeepHistory()
    {
        Store.SaveBudget(project, Direct, plan, null);
        var quota = Fresh;
        Store.Reserve(project, character, plan.Version, order, lines, quota);
        Assert.Equal(.00872m, Store.ReadBudget(project, Direct).Reserved);
        Assert.Throws<BudgetException>(() => Store.Reserve(project, character, plan.Version, order, lines, Fresh));
        var actual = new Settlement(100, .008m);
        Store.Reconcile(project, order, actual);
        Store.Reconcile(project, order, actual);
        Assert.Throws<BudgetException>(() => Store.Reconcile(project, order, new(0, 0)));
        var next = plan with { Version = Guid.NewGuid(), Limit = 1, Rates = [new("test", ChargeKind.Take, .10m)] };
        Store.SaveBudget(project, Direct, next, plan.Version);
        Assert.Throws<BudgetException>(() => Store.Reserve(project, character, next.Version, Guid.NewGuid(), lines, quota));
        Assert.Throws<BudgetException>(() => Store.Reserve(project, character, plan.Version, Guid.NewGuid(), lines, Fresh));
        var second = Guid.NewGuid();
        var other = Guid.NewGuid();
        Store.Reserve(project, other, next.Version, second, lines, Fresh);
        Store.Reconcile(project, second, new(109, 1));
        var state = Store.ReadBudget(project, Direct);
        Assert.Equal(.008m, state.PaidFor(character));
        Assert.Equal(1.008m, state.Paid);
        Assert.Equal(.0109m, state.Orders[0].Estimate.Usd);
        Assert.Equal(.00872m, state.Orders[1].Estimate.Usd);
        Assert.Equal(0m, state.Reserved);
        Assert.Throws<BudgetException>(() => state.Check(lines, DateTimeOffset.UtcNow));
        Assert.Empty(Store.ReadBudget(project, BillingMode.Simulation).Orders);
    }

    [Fact]
    public void SharedSimulationDebitsOnceAndNeverResetsOnPlanSave()
    {
        var mode = BillingMode.Simulation;
        var other = Guid.NewGuid();
        var next = plan with { Version = Guid.NewGuid() };
        Store.SaveBudget(project, mode, plan, null);
        Store.SetTestQuota(109);
        Store.Simulate(project, character, plan.Version, order, lines);
        Assert.Throws<BudgetException>(() => Store.Simulate(project, character, plan.Version, order, lines));
        Store.SaveBudget(other, mode, next, null);
        Assert.Equal(BudgetBlock.QuotaExceeded, Assert.Throws<BudgetException>(() =>
            Store.Simulate(other, character, next.Version, Guid.NewGuid(), lines)).Reason);
        Assert.Equal(109, Store.ReadBudget(other, mode).Quota!.Used);
        Assert.Empty(Store.ReadBudget(other, mode).Orders);
        Assert.Null(Store.ReadBudget(project, Direct).Quota);
        Assert.Throws<BudgetException>(() => Store.SaveBudget(project, mode, next, null));
    }

    [Fact]
    public async Task PartialQuotaRemainsVisibleButCannotAuthorizeDesign()
    {
        await using var server = new LocalProviderServer();
        var preview = new VoiceDesign("Fictional artisan voice", new string('a', 100), "test");
        var pricing = plan with { Rates = [new("test", ChargeKind.Preview, .08m)] };
        Store.SaveBudget(server.Project, Direct, pricing, null);
        using var client = server.Client(billing: new(Store, character, plan.Version));
        server.Enqueue(Reply.Json("""{"character_count":42}"""));
        var failure = await Assert.ThrowsAsync<BudgetException>(() => client.DesignAsync(preview,
            Approval<VoiceDesign>.Confirm(server.Project, preview), TestContext.Current.CancellationToken));
        Assert.Equal(BudgetBlock.NoQuota, failure.Reason);
        var snapshot = Store.ReadBudget(server.Project, Direct);
        Assert.Equal(42, snapshot.Quota!.Used);
        Assert.Null(snapshot.Quota.Limit);
        Assert.Empty(snapshot.Orders);
        Assert.Equal("GET", Assert.Single(server.Requests).Method);
    }

    [Theory]
    [InlineData(500)]
    [InlineData(403)]
    [InlineData(200)]
    public async Task LocalAdapterReservesBeforePostAndDoesNotInferBilling(int code)
    {
        await using var server = new LocalProviderServer();
        Store.SaveBudget(server.Project, Direct, plan, null);
        using var client = server.Client(billing: new(Store, character, plan.Version));
        var request = new SynthesisRequest(Guid.NewGuid(), Guid.NewGuid(), new string('a', 109), "de", "voice", "test");
        var approval = Approval<SynthesisRequest>.Confirm(server.Project, request);
        var token = TestContext.Current.CancellationToken;
        server.Enqueue(Reply.Json("""{"character_count":0,"character_limit":108}"""));
        await Assert.ThrowsAsync<BudgetException>(() => client.SynthesizeAsync(request,
            Approval<SynthesisRequest>.Confirm(server.Project, request), token));
        Assert.Equal("GET", Assert.Single(server.Requests).Method);
        server.Enqueue(Reply.Json("""{"character_count":0,"character_limit":109}"""));
        var wave = AudioTests.Tone(.1, 200);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), 24000);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(28), 48000);
        server.Enqueue(new(wave, "audio/wav", code));
        if (code == 200) Assert.Equal(wave, await client.SynthesizeAsync(request, approval, token));
        else await Assert.ThrowsAsync<ProviderException>(() => client.SynthesizeAsync(request, approval, token));
        var state = Store.ReadBudget(server.Project, Direct);
        Assert.Equal(approval.OrderId, Assert.Single(state.Orders).Id);
        Assert.Equal(code != 403, state.Pending);
        Assert.Equal(code == 403 ? 0m : .00872m, state.Reserved);
        Assert.Single(server.Requests, r => r.Method == "POST");
        Assert.Equal(0m, state.Paid);
    }
}

public sealed partial class DesktopTests
{
    [AvaloniaFact]
    public void BudgetSimulationUsesCurrentRevisionsAndSeparateLanguages()
    {
        var root = Directory.CreateTempSubdirectory("tvs-budget-ui-");
        var store = new LocalStore(root.FullName);
        var studio = new Studio(store) { UiLanguage = "de" };
        var project = studio.AddCharacter(studio.Create("Grimbel Tower Defence").Id, "Baumeister");
        var token = TestContext.Current.CancellationToken;
        studio.Import(studio.PreviewImport(project.Id, project.LastCharacter!.Value,
            Path.Combine(AppContext.BaseDirectory, "baumeister.json"), token), token);
        var shell = new Shell(studio, new WaveReader(store), new AudioPlayer(new MissingDevice()));
        var window = new MainWindow { DataContext = shell, Height = 840, Width = 1210 };
        try
        {
            window.Show();
            shell.Cards.Single().Open.Execute(null);
            Click(window, shell.NavigateCommand, "budget");
            var panel = Assert.IsType<BudgetPanel>(shell.Costs);
            Assert.False(panel.CanSimulate);
            panel.Model = "Eleven v4";
            panel.Price = "0,08";
            Assert.Equal("0,00872 USD", panel.Total);
            panel.All = true;
            Assert.Equal("0,0188 USD", panel.Total);
            panel.All = false;
            panel.Limit = "0,05";
            Click(window, panel.SaveCommand);
            Assert.False(panel.CanSimulate);
            panel.TestCharacters = "1000";
            Click(window, panel.SetQuotaCommand);
            Assert.True(panel.CanSimulate);
            Click(window, panel.SimulateCommand);
            Assert.Equal("0,00872 USD", panel.Paid);
            Assert.Equal("891 Zeichen", panel.Balance);
            Capture(window, shell.Text.Budget, "budget-de");
            Click(window, shell.SwitchCommand, "en");
            Assert.Equal("0.00872 USD", panel.Total);
            Capture(window, shell.Text.Budget, "budget-en");
            panel.Provider = true;
            Assert.Equal("Unknown", panel.Balance);
            Assert.False(panel.CanSimulate);
            Click(window, shell.NavigateCommand, "budget");
            Assert.Equal("0.00872 USD", shell.Costs!.Paid);
        }
        finally { window.Close(); root.Delete(true); }
    }
}
