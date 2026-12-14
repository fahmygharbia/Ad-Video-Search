namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// The two quota rules that are the product's rather than a plan's: how many requests one account
/// may have in flight, and how long a new free account is held to half its plan.
/// </summary>
/// <remarks>
/// The counters themselves are not here any more. They belong to the plan an account is on, which an
/// administrator defines at runtime, so this record holds only what is the same for every account
/// and every plan.
/// </remarks>
public sealed record QuotaOptions(
    int ConcurrentSearches,
    int ConcurrentDownloads,
    int NewAccountRampDays)
{
    /// <summary>The design's starting values, so a test can assert them without reading a file.</summary>
    public static QuotaOptions Design { get; } = new(1, 2, 7);
}
