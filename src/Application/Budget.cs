using TVS.Core;

namespace TVS.Application;

public enum BillingMode { Simulation, Provider }
public enum ChargeKind { Take, Preview, SaveVoice }
public enum BudgetBlock { MissingPrice, Expired, NoLimit, NoQuota, QuotaExceeded, BudgetExceeded,
    Unresolved, Changed, Empty, Duplicate, Invalid }

public sealed class BudgetException(BudgetBlock reason) : Exception(reason.ToString())
{
    public BudgetBlock Reason { get; } = reason;
}

// All amounts are decimal USD. A new plan version freezes one set of model tariffs.
public sealed record Tariff(string Model, ChargeKind Kind, decimal PerThousand, decimal Fixed = 0,
    decimal Minimum = 0);
public sealed record BudgetPlan(Guid Version, decimal? Limit, DateTimeOffset ValidFrom,
    DateTimeOffset ValidUntil, Tariff[] Rates, int Takes = 1, bool AllLanguages = false, int PreviewCharacters = 0);
public sealed record Usage(string Model, ChargeKind Kind, int Characters, string Language,
    Guid? Revision = null, int Count = 1)
{
    public static Usage Take(SynthesisRequest line) => new(line.ModelId, ChargeKind.Take,
        line.Text.EnumerateRunes().Count(), line.LanguageTag, line.RevisionId);
}

public sealed record Estimate(long Characters, decimal Usd);
public sealed record Settlement(long Characters, decimal Usd, bool Rejected = false);
public sealed record CostOrder(Guid Id, Guid Project, Guid Character, Guid Version, DateTimeOffset Created,
    Usage[] Lines, Estimate Estimate, CharacterQuota Quota, Settlement? Actual = null);
public sealed record BudgetState(BudgetPlan? Plan, CharacterQuota? Quota, CostOrder[] Orders, bool Pending)
{
    public decimal Paid => Orders.Sum(o => o.Actual?.Usd ?? 0);
    public decimal Reserved => Orders.Where(o => o.Actual is null).Sum(o => o.Estimate.Usd);
    public decimal? Available => Plan?.Limit - Paid - Reserved;
    public decimal PaidFor(Guid character) => Orders.Where(o => o.Character == character).Sum(o => o.Actual?.Usd ?? 0);

    public static Estimate Price(BudgetPlan? plan, Usage[] lines, DateTimeOffset now)
    {
        if (lines.Length == 0) throw new BudgetException(BudgetBlock.Empty);
        if (plan is null) throw new BudgetException(BudgetBlock.MissingPrice);
        if (now < plan.ValidFrom || now >= plan.ValidUntil) throw new BudgetException(BudgetBlock.Expired);
        long characters = 0;
        decimal total = 0;
        foreach (var line in lines)
        {
            if (line.Count <= 0 || line.Characters < 0 || string.IsNullOrWhiteSpace(line.Model) ||
                (line.Kind != ChargeKind.SaveVoice && line.Characters == 0))
                throw new BudgetException(BudgetBlock.Invalid);
            var rate = plan.Rates.SingleOrDefault(r => r.Model == line.Model && r.Kind == line.Kind)
                ?? throw new BudgetException(BudgetBlock.MissingPrice);
            if (rate.PerThousand < 0 || rate.Fixed < 0 || rate.Minimum < 0)
                throw new BudgetException(BudgetBlock.Invalid);
            characters = checked(characters + (long)line.Characters * line.Count);
            total += Math.Max(rate.Minimum, rate.Fixed + line.Characters * rate.PerThousand / 1000m) * line.Count;
        }
        return new(characters, total);
    }

    public Estimate Check(Usage[] lines, DateTimeOffset now)
    {
        if (Pending) throw new BudgetException(BudgetBlock.Unresolved);
        var estimate = Price(Plan, lines, now);
        if (Available is not decimal available) throw new BudgetException(BudgetBlock.NoLimit);
        if (estimate.Usd > available) throw new BudgetException(BudgetBlock.BudgetExceeded);
        if (Quota is not { Used: long used, Limit: long limit } || used < 0 || limit < 0)
            throw new BudgetException(BudgetBlock.NoQuota);
        if (Quota.RetrievedAt > now || now - Quota.RetrievedAt >= TimeSpan.FromMinutes(5))
            throw new BudgetException(BudgetBlock.Expired);
        if (estimate.Characters > limit - used) throw new BudgetException(BudgetBlock.QuotaExceeded);
        return estimate;
    }
}

public interface ICostBook
{
    BudgetState ReadBudget(Guid project, BillingMode mode);
    void SaveBudget(Guid project, BillingMode mode, BudgetPlan plan, Guid? previousVersion);
    void RecordQuota(Guid project, CharacterQuota quota);
    void SetTestQuota(long characters);
    CostOrder Reserve(Guid project, Guid character, Guid version, Guid orderId, Usage[] lines,
        CharacterQuota quota);
    void Reconcile(Guid project, Guid orderId, Settlement actual);
    void Simulate(Guid project, Guid character, Guid version, Guid orderId, Usage[] lines);
}
