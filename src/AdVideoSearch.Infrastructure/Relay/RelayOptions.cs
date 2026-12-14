using System.ComponentModel.DataAnnotations;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// The relay's configuration, keys and defaults from design Appendix B. Every member is
/// validated at startup so a missing key fails the deploy rather than the first download
/// (design 12.2).
/// </summary>
public sealed class RelayOptions
{
    public const string SectionName = "Relay";

    [Required(AllowEmptyStrings = false)]
    public string TempRoot { get; set; } = string.Empty;

    [Range(1, 1440)]
    public int MaxAgeMinutes { get; set; }

    [Range(1, 600)]
    public int AbandonSeconds { get; set; }

    [Range(1, long.MaxValue)]
    public long PerUserMaxBytes { get; set; }

    [Range(1, long.MaxValue)]
    public long GlobalMaxBytes { get; set; }

    /// <summary>
    /// The per-batch cap (M5). A batch holds at most this many ads, and a request above it is
    /// refused with a sentence rather than truncated, because a silently shortened archive is worse
    /// than a refused one.
    /// </summary>
    [Range(1, 200)]
    public int MaxBatchItems { get; set; } = 20;
}
