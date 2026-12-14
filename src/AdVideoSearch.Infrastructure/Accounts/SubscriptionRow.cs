using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// An account's one subscription. The unique index on <see cref="AccountId"/> is the "one plan per
/// account" rule, enforced where it cannot be raced.
/// </summary>
public sealed class SubscriptionRow
{
    public Guid Id { get; set; }

    public Guid AccountId { get; set; }

    public Guid PlanId { get; set; }

    public SubscriptionStatus Status { get; set; }

    public DateTimeOffset PeriodStart { get; set; }

    /// <summary>Null means the period does not end, which is how the free plan is held.</summary>
    public DateTimeOffset? PeriodEnd { get; set; }

    /// <summary>A payment provider's own reference, once a provider exists. Nothing writes it yet.</summary>
    public string? ExternalReference { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public PlanRow? Plan { get; set; }
}
