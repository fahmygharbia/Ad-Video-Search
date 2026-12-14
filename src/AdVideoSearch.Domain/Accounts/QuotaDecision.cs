namespace AdVideoSearch.Domain.Accounts;

/// <summary>
/// Whether a request may run. A refusal always names the limit, the cap it hit and when the
/// request could be tried again, because a refusal the user cannot act on is the same as a silent
/// failure.
/// </summary>
public sealed record QuotaDecision(bool Allowed, QuotaLimit? Limit, int Cap, TimeSpan RetryAfter, int? Remaining)
{
    public static QuotaDecision Allow { get; } = new(true, null, 0, TimeSpan.Zero, null);

    public static QuotaDecision Refuse(QuotaLimit limit, int cap, TimeSpan retryAfter, int? remaining = null) =>
        new(false, limit, cap, retryAfter, remaining);
}
