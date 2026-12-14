using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// One fact about a subscription: what changed, who changed it, from where, and when. It is
/// append-only, which is what makes it the seam a payment provider plugs into later.
/// </summary>
public sealed class SubscriptionEventRow
{
    public Guid Id { get; set; }

    /// <summary>
    /// The ledger's order. Two facts can share an instant, because the clock a test or a fast
    /// administrator moves does not advance between them, so the timestamp alone cannot say which
    /// came first. The database assigns this, and it only ever grows.
    /// </summary>
    public long Seq { get; set; }

    public Guid AccountId { get; set; }

    public SubscriptionEventKind Kind { get; set; }

    public string? FromPlanCode { get; set; }

    public string? ToPlanCode { get; set; }

    public Guid? ActorAccountId { get; set; }

    public string ActorEmail { get; set; } = string.Empty;

    public PlanChangeSource Source { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    public string? Note { get; set; }

    public string? ExternalReference { get; set; }
}
