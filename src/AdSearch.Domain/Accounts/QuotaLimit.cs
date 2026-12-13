namespace AdSearch.Domain;

/// <summary>
/// The limits a signed-in user can hit (design 7.3, PRD 10.2). The value names what stopped the
/// request; the refusal sentence and the usage meter are both built from it, so a limit is never
/// identified by a string that two places can spell differently.
/// </summary>
public enum QuotaLimit
{
    /// <summary>20 searches an hour at the design's starting values, halved while the account ramps.</summary>
    SearchesPerHour,

    /// <summary>40 searches a day, halved while the account ramps.</summary>
    SearchesPerDay,

    /// <summary>30 downloads a day, halved while the account ramps.</summary>
    DownloadsPerDay,

    /// <summary>One search in flight at a time, so one user cannot hold every source slot.</summary>
    ConcurrentSearches,

    /// <summary>Two downloads in flight at a time.</summary>
    ConcurrentDownloads,
}
