using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// One top-ads record as the endpoint returned it, before the contract's mapping.
/// </summary>
/// <param name="MaterialId">
/// The record's own id. It is parsed because the endpoint sends one on every record, and it is
/// <em>not</em> used as <c>AdCard.AdId</c>: design 4.2 and PRD 5.2 say a Creative Center card has
/// no ad id and keys on its media URL. See the README for the discrepancy this records.
/// </param>
/// <param name="Ctr">The click-through rate the platform reports, as a percentage.</param>
/// <param name="LikeCount">The platform's own like count.</param>
public sealed record TikTokTopAd(
    string MaterialId,
    string? Title,
    string? BrandName,
    decimal? Ctr,
    long? LikeCount,
    string? IndustryKey,
    string? VideoId,
    TimeSpan? Duration,
    Uri? Cover,
    Uri? VideoUrl,
    int? Width,
    int? Height);

/// <summary>
/// One page of a top-ads list, with the platform's own count for the query.
/// </summary>
/// <param name="RawRecordCount">
/// How many records the page carried before parsing, which is what the parse-yield check needs.
/// </param>
public sealed record TikTokTopAdsPage(
    int PageIndex,
    IReadOnlyList<TikTokTopAd> Ads,
    int? TotalCount,
    bool HasMore,
    int RawRecordCount);

/// <summary>
/// One answer from the endpoint: the platform's code, its message, and the page when there is one.
/// </summary>
/// <param name="RawCode">The number the platform sent, kept for the log even when it is unknown.</param>
/// <param name="Code">The code as a member, or null when the platform sent one we do not know.</param>
public sealed record TikTokTopAdsResponse(
    int RawCode,
    TikTokEnvelopeCode? Code,
    string Message,
    TikTokTopAdsPage? Page);
