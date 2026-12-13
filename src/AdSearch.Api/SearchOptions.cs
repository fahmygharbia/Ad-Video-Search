using System.ComponentModel.DataAnnotations;

namespace AdSearch.Api;

/// <summary>
/// The pipeline's own configuration, keys and defaults from design Appendix B. Every member is
/// validated at startup so a missing key fails the deploy, not the first search.
/// </summary>
public sealed class SearchOptions
{
    public const string SectionName = "Search";

    [Range(1, 120)]
    public int PerSourceTimeoutSeconds { get; set; } = 20;

    [Range(1, 86_400)]
    public int SearchTtlSeconds { get; set; } = 600;

    [Range(1, 10_000)]
    public int SearchesPerHour { get; set; } = 20;

    [Range(1, 10_000)]
    public int SearchesPerDay { get; set; } = 40;

    [Range(1, 100)]
    public int ConcurrentSearches { get; set; } = 1;

    [Range(1, 10_000)]
    public int DownloadsPerDay { get; set; } = 30;

    [Range(1, 100)]
    public int ConcurrentDownloads { get; set; } = 2;

    /// <summary>The design's "half limits for the first week" (Appendix B: Quota:NewAccountRampDays).</summary>
    [Range(0, 90)]
    public int NewAccountRampDays { get; set; } = 7;

    public TimeSpan PerSourceTimeout => TimeSpan.FromSeconds(PerSourceTimeoutSeconds);

    public TimeSpan CacheTtl => TimeSpan.FromSeconds(SearchTtlSeconds);

    public Application.Accounts.QuotaOptions Quota => new(
        SearchesPerHour,
        SearchesPerDay,
        ConcurrentSearches,
        DownloadsPerDay,
        ConcurrentDownloads,
        NewAccountRampDays);
}
