namespace AdVideoSearch.Infrastructure.Sources.Meta;

/// <summary>
/// One parsed record from the relay JSON (design 2.1). Every member the platform may omit is
/// nullable here; the capability map says which of them the adapter promises to fill.
/// </summary>
public sealed record MetaRecord(
    string AdArchiveId,
    string? PageName,
    string? PageId,
    DateTimeOffset? StartDate,
    DateTimeOffset? EndDate,
    bool? IsActive,
    string? Body,
    string? Title,
    string? CtaText,
    string? LinkUrl,
    string? Caption,
    string? DisplayFormat,
    string? ImageUrl,
    string? VideoHdUrl,
    string? VideoSdUrl,
    string? VideoPreviewImageUrl,
    int CardCount)
{
    /// <summary>True when the record carries a playable video file, which is what a download needs.</summary>
    public bool HasVideo => VideoHdUrl is not null || VideoSdUrl is not null;
}

/// <summary>
/// One search document as the parser sees it: the platform's own count for the query, the records
/// it shipped, and how many nodes it shipped that would not parse.
/// </summary>
public sealed record MetaSearchPage(
    int TotalAvailable,
    IReadOnlyList<MetaRecord> Records,
    int SkippedNodes,
    bool HasNextPage,
    string? EndCursor);
