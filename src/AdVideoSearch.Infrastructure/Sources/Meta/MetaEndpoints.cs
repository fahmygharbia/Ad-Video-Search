using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.Meta;

/// <summary>
/// Every host, path, query key and measured constant for the Meta Ad Library lives here and
/// nowhere else (design 4.5, step 2). The platform's host name appears once, in
/// <see cref="BaseAddress"/>.
/// </summary>
public static class MetaEndpoints
{
    /// <summary>
    /// The hosts Meta serves creative images from. They live here because this is the one place a
    /// provider host name is allowed to appear (design 4.5, step 2); the API's image proxy reads
    /// this list and refuses any other host, so the browser never contacts a platform CDN
    /// (PRD 5.2, 5.5).
    /// </summary>
    public static IReadOnlyList<string> ThumbnailHostSuffixes { get; } =
    [
        "fbcdn.net",
    ];

    public static readonly Uri BaseAddress = new("https://www.facebook.com/", UriKind.Absolute);

    /// <summary>The library path. The document request is the one that returns 403 plus a challenge.</summary>
    public const string SearchPath = "ads/library/";

    public const string CountryParameter = "country";
    public const string KeywordParameter = "q";
    public const string ActiveStatusParameter = "active_status";
    public const string AdTypeParameter = "ad_type";
    public const string SearchTypeParameter = "search_type";
    public const string MediaTypeParameter = "media_type";

    public const string ActiveStatusActive = "active";
    public const string AdTypeAll = "all";
    public const string SearchTypeKeyword = "keyword_unordered";
    public const string MediaTypeVideo = "video";
    public const string MediaTypeAll = "all";

    /// <summary>The relay JSON key that holds the records inside the 200 document (measured).</summary>
    public const string RelayRootKey = "ad_library_main";

    /// <summary>The node inside <see cref="RelayRootKey"/> that carries count, edges and page_info.</summary>
    public const string RelaySearchKey = "search_results_connection";

    /// <summary>The entry-point properties that echo the country and the query (measured).</summary>
    public const string EchoKey = "otherProps";

    /// <summary>The rate-limit error the platform returns on every pagination attempt (measured).</summary>
    public const int RateLimitErrorCode = 1_675_004;

    /// <summary>
    /// The one-page cap: twelve searches returned between 24 and 30 records, median 29 (measured).
    /// The adapter declares this and never asks for a second page.
    /// </summary>
    public const int MaxRecordsPerFetch = 30;

    public const int MeasuredRecordsMinimum = 24;

    public const int MeasuredRecordsMaximum = 30;

    /// <summary>About four seconds per search, 2.9 to 5.0 to first records (measured).</summary>
    public const double MeasuredSecondsPerSearch = 3.9;

    /// <summary>How long a captured media link is worth keeping: the design's media TTL (Appendix B).</summary>
    public const int MediaHintTtlSeconds = 600;

    /// <summary>The detail page for one ad, which is also the card's source link (PRD 5.2).</summary>
    public static Uri AdDetailUrl(string adArchiveId) =>
        new(BaseAddress, $"{SearchPath}?id={Uri.EscapeDataString(adArchiveId)}");

    /// <summary>
    /// The search URL for one query, composed in one place so query encoding, including Arabic
    /// keywords, is done once (design 5.1, step 2).
    /// </summary>
    public static Uri SearchUrl(AdQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);

        var country = CountryIsoCode(query.Country);

        var parameters = string.Join(
            '&',
            $"{ActiveStatusParameter}={ActiveStatusActive}",
            $"{AdTypeParameter}={AdTypeAll}",
            $"{CountryParameter}={country}",
            $"{KeywordParameter}={Uri.EscapeDataString(query.Keyword.Value)}",
            $"{SearchTypeParameter}={SearchTypeKeyword}",
            $"{MediaTypeParameter}={MediaType(query.VideoOnly)}");

        return new Uri(BaseAddress, SearchPath + "?" + parameters);
    }

    /// <summary>The library's own country codes. Meta covers every country the product offers.</summary>
    public static string CountryIsoCode(CountryCode country) => country switch
    {
        CountryCode.Egypt => "EG",
        CountryCode.SaudiArabia => "SA",
        CountryCode.UnitedArabEmirates => "AE",
        CountryCode.UnitedStates => "US",
        _ => throw new AdapterFaultException(
            AdapterFault.NotSupported,
            $"Meta has no measured country code for {country}."),
    };

    public static string MediaType(bool videoOnly) => videoOnly ? MediaTypeVideo : MediaTypeAll;

    /// <summary>True when a document is the platform's rate-limit answer rather than a result list.</summary>
    public static bool IsRateLimitDocument(string document) =>
        document.Contains(RateLimitErrorCode.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
