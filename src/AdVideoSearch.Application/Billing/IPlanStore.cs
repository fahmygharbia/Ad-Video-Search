using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Billing;

/// <summary>
/// The plan catalogue. Plans are rows an administrator writes at runtime, so this is the only way
/// the product learns what a plan grants.
/// </summary>
public interface IPlanStore
{
    Task<IReadOnlyList<PlanRecord>> ListAsync(bool includeInactive, CancellationToken ct);

    Task<PlanRecord?> FindAsync(Guid id, CancellationToken ct);

    Task<PlanRecord?> FindByCodeAsync(string code, CancellationToken ct);

    Task<PlanRecord> AddAsync(PlanDraft draft, CancellationToken ct);

    /// <summary>Replaces the plan's price, counters, ordering, active flag and every translation.</summary>
    Task<PlanRecord?> UpdateAsync(Guid id, PlanDraft draft, CancellationToken ct);

    /// <summary>
    /// Creates the free plan if the catalogue has none, and leaves an existing one untouched: a
    /// seeded row an administrator has since edited must not be overwritten by a restart.
    /// </summary>
    Task<PlanRecord> EnsureSeedAsync(FreePlanSeed seed, CancellationToken ct);

    Task AppendEventAsync(PlanEventRecord record, CancellationToken ct);

    Task<IReadOnlyList<PlanEventRecord>> EventsAsync(Guid planId, int limit, CancellationToken ct);
}
