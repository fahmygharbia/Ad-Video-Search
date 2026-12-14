using AdVideoSearch.Application.Billing;
using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Tests.Unit.Accounts;

/// <summary>
/// The plan the quota gate reads, as a test sets it. A plan change here is a plan change in the
/// catalogue: the gate keeps no copy of the numbers, so the next call enforces whatever this returns.
/// </summary>
internal sealed class StubPlanResolver : IPlanResolver
{
    public StubPlanResolver(PlanRecord plan) => Plan = plan ?? throw new ArgumentNullException(nameof(plan));

    public PlanRecord Plan { get; set; }

    public Task<EffectivePlan> ResolveAsync(Guid accountId, DateTimeOffset now, CancellationToken ct) =>
        Task.FromResult(new EffectivePlan(Plan, null, Plan.IsFree, Plan.IsFree ? EffectivePlanRule.NoSubscription : null));

    /// <summary>A plan with the given counters, priced or free, which is all these tests need.</summary>
    public static PlanRecord PlanWith(
        int searchesPerHour,
        int searchesPerDay,
        int downloadsPerDay,
        bool free = true,
        string code = "free") =>
        new(
            Guid.NewGuid(),
            code,
            free ? 0m : 19m,
            "USD",
            PlanInterval.Month,
            new PlanQuota(searchesPerHour, searchesPerDay, downloadsPerDay),
            0,
            IsActive: true,
            [new PlanTranslation("en", "Plan", "A plan for a test.")]);

    /// <summary>The numbers this product shipped with, as the free plan the seed creates.</summary>
    public static PlanRecord Free() => PlanWith(20, 40, 30);
}

/// <summary>
/// Registration's call to put a new account on the free plan, recorded rather than performed: what
/// the account tests assert is that the call happened, at the moment the account was created.
/// </summary>
internal sealed class RecordingPlanStarter : IAccountPlanStarter
{
    public List<(Guid AccountId, DateTimeOffset Now)> Started { get; } = [];

    public Task<SubscriptionRecord?> StartFreeAsync(Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        Started.Add((accountId, now));

        return Task.FromResult<SubscriptionRecord?>(null);
    }
}
