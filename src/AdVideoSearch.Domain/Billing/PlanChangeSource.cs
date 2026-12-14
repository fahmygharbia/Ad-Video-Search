namespace AdVideoSearch.Domain.Billing;

/// <summary>
/// Who a subscription change came from. <see cref="PaymentProvider"/> exists before any provider
/// does: the ledger has the column, so adding a provider later is a new caller rather than a
/// migration and a rewrite of the history.
/// </summary>
public enum PlanChangeSource
{
    /// <summary>An administrator, through the admin surface.</summary>
    Admin,

    /// <summary>The system itself: a lapse observed, or the free plan an account starts on.</summary>
    System,

    /// <summary>A payment provider reporting what it did. Nothing calls this yet.</summary>
    PaymentProvider,
}
