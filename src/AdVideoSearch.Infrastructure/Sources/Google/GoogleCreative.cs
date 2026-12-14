using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Sources.Google;

/// <summary>
/// One record as the endpoint returned it, before the contract's mapping. <see cref="NumServedDays"/>
/// is parsed because the design lists daysShown as a measured field; it has no member on
/// <c>AdCard</c> (design 4.2 derives DaysRunning from the run dates instead), so the card does
/// not carry it.
/// </summary>
public sealed record GoogleCreative(
    string AdvertiserId,
    string CreativeId,
    string? AdvertiserName,
    string? Domain,
    MediaType MediaType,
    DateOnly FirstShown,
    DateOnly LastShown,
    int NumServedDays,
    bool AdvertiserUnverified,
    Uri? Thumbnail,
    Uri? PreviewLoader,
    Uri SourceUrl);

/// <summary>One page of a creatives search.</summary>
/// <param name="Creatives">The records that parsed.</param>
/// <param name="NextPageToken">The token for the following page, or null on the last page.</param>
/// <param name="TotalAvailable">The platform's own count for the query.</param>
/// <param name="RawRecordCount">
/// How many records the page carried before parsing, which is what the parse-yield check needs.
/// </param>
public sealed record GoogleSearchPage(
    IReadOnlyList<GoogleCreative> Creatives,
    string? NextPageToken,
    int? TotalAvailable,
    int RawRecordCount);
