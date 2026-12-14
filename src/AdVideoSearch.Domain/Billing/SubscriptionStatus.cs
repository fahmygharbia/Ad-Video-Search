namespace AdVideoSearch.Domain.Billing;

/// <summary>
/// Where a subscription stands. <see cref="Lapsed"/> is the state the system reaches on its own when
/// the period runs out: a subscription that ended is not cancelled, because nobody cancelled it, and
/// the account's fallback is the same either way.
/// </summary>
public enum SubscriptionStatus
{
    /// <summary>In force: the plan it names is the one the quota gate reads.</summary>
    Active,

    /// <summary>The period ended without a renewal, so the account fell back to the free plan.</summary>
    Lapsed,

    /// <summary>Ended on purpose by an administrator or a provider, so the account fell back to the free plan.</summary>
    Cancelled,
}
