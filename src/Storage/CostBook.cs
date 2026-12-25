using System.Text.Json;
using Microsoft.Data.Sqlite;
using TVS.Application;

namespace TVS.Storage;

// Project DBs cannot coordinate competing writers. Keep one ledger per local profile and
// mode. Until an account identifier is available, all projects share the same interlock.
public sealed partial class LocalStore : ICostBook
{
    private T Ledger<T>(BillingMode mode, Func<SqliteConnection, T> action)
    {
        string file = mode == BillingMode.Provider ? "costs.sqlite" : "simulation.sqlite";
        try
        {
            using var db = Schema.Open(Path.Combine(root, file), true);
            using var transaction = db.BeginTransaction(deferred: false);
            Execute(db, """
                CREATE TABLE IF NOT EXISTS plans(
                    seq INTEGER PRIMARY KEY, project TEXT NOT NULL, version TEXT UNIQUE NOT NULL, body TEXT NOT NULL);
                CREATE INDEX IF NOT EXISTS project_plan ON plans(project,seq);
                CREATE TABLE IF NOT EXISTS orders(
                    seq INTEGER PRIMARY KEY, project TEXT NOT NULL, id TEXT UNIQUE NOT NULL,
                    body TEXT NOT NULL, actual TEXT, settled INTEGER);
                CREATE INDEX IF NOT EXISTS project_order ON orders(project,seq);
                CREATE TABLE IF NOT EXISTS quota(scope TEXT PRIMARY KEY, body TEXT NOT NULL);
                """);
            var result = action(db);
            transaction.Commit();
            return result;
        }
        catch (Exception ex) when (ex is SqliteException or JsonException or InvalidCastException)
        {
            throw new InvalidDataException("Cannot access cost ledger.", ex);
        }
    }

    private static T Decode<T>(string text) => JsonSerializer.Deserialize<T>(text) ?? throw new InvalidDataException();

    private static BudgetState Snapshot(SqliteConnection db, Guid project, BillingMode mode)
    {
        var plan = Scalar(db, "SELECT body FROM plans WHERE project=$p ORDER BY seq DESC LIMIT 1", ("$p", project));
        var quota = Scalar(db, "SELECT body FROM quota WHERE scope=$s",
            ("$s", mode == BillingMode.Provider ? project : Guid.Empty));
        var pending = Scalar(db, "SELECT 1 FROM orders WHERE actual IS NULL LIMIT 1") != null;
        using var select = Command(db, "SELECT body,actual FROM orders WHERE project=$p ORDER BY seq DESC", ("$p", project));
        using var rows = select.ExecuteReader();
        List<CostOrder> history = [];
        while (rows.Read())
        {
            var order = Decode<CostOrder>(rows.GetString(0));
            history.Add(order with { Actual = rows.IsDBNull(1) ? null : Decode<Settlement>(rows.GetString(1)) });
        }
        return new(plan is string p ? Decode<BudgetPlan>(p) : null,
            quota is string q ? Decode<CharacterQuota>(q) : null, [.. history], pending);
    }

    public BudgetState ReadBudget(Guid project, BillingMode mode) => Ledger(mode, db => Snapshot(db, project, mode));

    public void SaveBudget(Guid project, BillingMode mode, BudgetPlan plan, Guid? previousVersion) =>
        Ledger(mode, db =>
        {
            if (project == Guid.Empty || plan.Version == Guid.Empty || plan.Limit < 0 ||
                plan.ValidUntil <= plan.ValidFrom || plan.Takes < 1 || plan.PreviewCharacters < 0 ||
                plan.Rates.Any(r => r.Minimum < 0 || r.PerThousand < 0 || r.Fixed < 0 || string.IsNullOrWhiteSpace(r.Model)) ||
                plan.Rates.DistinctBy(r => (r.Model, r.Kind)).Count() != plan.Rates.Length)
                throw new BudgetException(BudgetBlock.Invalid);
            if (Snapshot(db, project, mode).Plan?.Version != previousVersion)
                throw new BudgetException(BudgetBlock.Changed);
            Execute(db, "INSERT INTO plans(project,version,body) VALUES($p,$v,$b)",
                ("$p", project), ("$v", plan.Version), ("$b", JsonSerializer.Serialize(plan)));
            return true;
        });

    private static void PutQuota(SqliteConnection db, Guid scope, CharacterQuota quota) =>
        Execute(db, "INSERT OR REPLACE INTO quota(scope,body) VALUES($s,$b)",
            ("$s", scope), ("$b", JsonSerializer.Serialize(quota)));

    public void RecordQuota(Guid project, CharacterQuota quota) => Ledger(BillingMode.Provider, db =>
    {
        if (project == Guid.Empty) throw new BudgetException(BudgetBlock.Invalid);
        PutQuota(db, project, quota);
        return true;
    });

    public void SetTestQuota(long characters) => Ledger(BillingMode.Simulation, db =>
    {
        if (characters < 0) throw new BudgetException(BudgetBlock.Invalid);
        PutQuota(db, Guid.Empty, new(0, characters, DateTimeOffset.UtcNow));
        return true;
    });

    public CostOrder Reserve(Guid project, Guid character, Guid version, Guid orderId, Usage[] lines,
        CharacterQuota quota) => Ledger(BillingMode.Provider, db =>
    {
        // Reject even a freshly fetched snapshot if another writer settled after its retrieval.
        if (Scalar(db, "SELECT MAX(settled) FROM orders") is long last && quota.RetrievedAt.UtcTicks <= last)
            throw new BudgetException(BudgetBlock.Expired);
        PutQuota(db, project, quota);
        return Insert(db, BillingMode.Provider, project, character, version, orderId, lines);
    });

    private static CostOrder Insert(SqliteConnection db, BillingMode mode, Guid project, Guid character,
        Guid version, Guid orderId, Usage[] lines)
    {
        if (character == Guid.Empty || orderId == Guid.Empty) throw new BudgetException(BudgetBlock.Invalid);
        if (Scalar(db, "SELECT 1 FROM orders WHERE id=$id", ("$id", orderId)) != null)
            throw new BudgetException(BudgetBlock.Duplicate);
        var state = Snapshot(db, project, mode);
        if (state.Plan?.Version != version) throw new BudgetException(BudgetBlock.Changed);
        var now = DateTimeOffset.UtcNow;
        var estimate = state.Check(lines, now);
        var order = new CostOrder(orderId, project, character, version, now, lines, estimate, state.Quota!);
        Execute(db, "INSERT INTO orders(project,id,body) VALUES($p,$id,$b)",
            ("$p", project), ("$id", orderId), ("$b", JsonSerializer.Serialize(order)));
        return order;
    }

    // Only call with explicit evidence for this order, never with a balance delta.
    public void Reconcile(Guid project, Guid orderId, Settlement actual) => Ledger(BillingMode.Provider, db =>
    {
        Settle(db, project, orderId, actual);
        return true;
    });

    private static void Settle(SqliteConnection db, Guid project, Guid orderId, Settlement actual)
    {
        if (actual.Usd < 0 || actual.Characters < 0 || (actual.Rejected && actual != new Settlement(0, 0, true))) throw new BudgetException(BudgetBlock.Invalid);
        var previous = Scalar(db, "SELECT actual FROM orders WHERE project=$p AND id=$id",
            ("$p", project), ("$id", orderId));
        if (previous is string json && Decode<Settlement>(json) == actual) return;
        if (previous is not DBNull) throw new BudgetException(BudgetBlock.Changed);
        Execute(db, "UPDATE orders SET actual=$a,settled=$t WHERE id=$id AND project=$p",
            ("$a", JsonSerializer.Serialize(actual)), ("$t", DateTimeOffset.UtcNow.UtcTicks),
            ("$id", orderId), ("$p", project));
    }

    public void Simulate(Guid project, Guid character, Guid version, Guid orderId, Usage[] lines) =>
        Ledger(BillingMode.Simulation, db =>
        {
            var order = Insert(db, BillingMode.Simulation, project, character, version, orderId, lines);
            var cost = order.Estimate;
            Settle(db, project, orderId, new(cost.Characters, cost.Usd));
            PutQuota(db, Guid.Empty, order.Quota with { Used = order.Quota.Used + cost.Characters });
            return true;
        });
}
