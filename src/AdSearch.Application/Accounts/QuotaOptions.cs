namespace AdSearch.Application.Accounts;

/// <summary>
/// The quota numbers from design Appendix B, keyed to PRD 10.2. They are configuration, not code:
/// a plan change is a deploy setting and no enforcement point changes.
/// </summary>
/// <remarks>
/// <see cref="NewAccountRampDays"/> is the design's "half limits for the first week". It applies to
/// the three counters the design names (searches an hour, searches a day, downloads a day). It does
/// not touch concurrency: one search and two downloads are already the floor, and halving them
/// would mean zero.
/// </remarks>
public sealed record QuotaOptions(
    int SearchesPerHour,
    int SearchesPerDay,
    int ConcurrentSearches,
    int DownloadsPerDay,
    int ConcurrentDownloads,
    int NewAccountRampDays)
{
    /// <summary>The design's starting values, so a test can assert them without reading a file.</summary>
    public static QuotaOptions Design { get; } = new(20, 40, 1, 30, 2, 7);

    /// <summary>The limits for an account of this age: the full numbers, or half of them while it ramps.</summary>
    public QuotaLimits ForAccount(TimeSpan accountAge)
    {
        if (accountAge >= TimeSpan.FromDays(NewAccountRampDays))
        {
            return new QuotaLimits(SearchesPerHour, SearchesPerDay, DownloadsPerDay, ConcurrentSearches, ConcurrentDownloads);
        }

        return new QuotaLimits(
            Half(SearchesPerHour),
            Half(SearchesPerDay),
            Half(DownloadsPerDay),
            ConcurrentSearches,
            ConcurrentDownloads);
    }

    /// <summary>Half, never below one: a limit of zero would lock a new account out of the product.</summary>
    private static int Half(int value) => Math.Max(1, value / 2);
}
