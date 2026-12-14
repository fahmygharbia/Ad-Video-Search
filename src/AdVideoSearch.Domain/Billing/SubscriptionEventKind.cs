namespace AdVideoSearch.Domain.Billing;

/// <summary>
/// What happened to a subscription. Every change is one of these, recorded with who made it and
/// when, which is the seam a payment provider plugs into later: a provider's change is the same
/// kind of fact as an administrator's, and it lands in the same ledger.
/// </summary>
public enum SubscriptionEventKind
{
    /// <summary>An account was put on a plan it had none of, including the free plan at registration.</summary>
    PlanAssigned,

    /// <summary>An account moved from one plan to another.</summary>
    PlanChanged,

    /// <summary>A subscription was ended on purpose.</summary>
    Cancelled,

    /// <summary>The period ran out and the account fell back to the free plan.</summary>
    Lapsed,

    /// <summary>The period was extended without changing the plan.</summary>
    Renewed,
}
