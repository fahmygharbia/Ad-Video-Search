namespace AdVideoSearch.Domain.Accounts;

/// <summary>
/// The limits a signed-in user can hit (design 7.3, PRD 10.2). The value names what stopped the
/// request; the refusal sentence and the usage meter are both built from it, so a limit is never
/// identified by a string that two places can spell differently.
/// </summary>
public enum QuotaLimit
{
    /// <summary>The plan's hourly search allowance, halved while a new free account ramps.</summary>
    SearchesPerHour,

    /// <summary>The plan's daily search allowance, halved while a new free account ramps.</summary>
    SearchesPerDay,

    /// <summary>The plan's daily download allowance, halved while a new free account ramps.</summary>
    DownloadsPerDay,

    /// <summary>One search in flight at a time, so one user cannot hold every source slot. The same for every plan.</summary>
    ConcurrentSearches,

    /// <summary>Two downloads in flight at a time. The same for every plan.</summary>
    ConcurrentDownloads,
}
