using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// Every host, path, query key, header name and measured constant for TikTok lives here and
/// nowhere else (design 4.5, step 2). The platform's host name appears once, in
/// <see cref="BaseAddress"/>.
/// </summary>
/// <remarks>
/// Every number and every accepted value below was measured against the live endpoint on
/// 13 December 2026 from this host, signed out, with no cookies (see
/// <c>tests/Fixtures/tiktok/creative-center/capture.json</c>).
/// </remarks>
public static class TikTokEndpoints
{
    /// <summary>
    /// The hosts TikTok serves creative images from. They live here because this is the one place a
    /// provider host name is allowed to appear (design 4.5, step 2); the API's image proxy reads
    /// this list and refuses any other host, so the browser never contacts a platform CDN
    /// (PRD 5.2, 5.5).
    /// </summary>
    public static IReadOnlyList<string> ThumbnailHostSuffixes { get; } =
    [
        "tiktokcdn.com",
        "tiktokcdn-us.com",
    ];

    public static readonly Uri BaseAddress = new("https://ads.tiktok.com/", UriKind.Absolute);

    /// <summary>The Creative Center top-ads list, the one measured endpoint (GET, JSON).</summary>
    public const string TopAdsListPath = "/creative_radar_api/v1/top_ads/v2/list";

    /// <summary>The site's own top-ads page, which is the card's source link and where the salt lives.</summary>
    public const string TopAdsPagePath = "/business/creativecenter/inspiration/topads/pc/en";

    public const string PeriodParameter = "period";
    public const string PageParameter = "page";
    public const string LimitParameter = "limit";
    public const string OrderByParameter = "order_by";
    public const string CountryParameter = "country_code";
    public const string KeywordParameter = "keyword";

    public const string RegionQueryKey = "region";

    /// <summary>The three headers the endpoint requires (measured: no cookie, no token, nothing else).</summary>
    public const string WebIdHeader = "web-id";

    public const string TimestampHeader = "timestamp";

    public const string UserSignHeader = "user-sign";

    /// <summary>
    /// The only two <c>order_by</c> values the endpoint accepts (measured: <c>ctr</c> and
    /// <c>like</c> answer code 0; <c>cost</c>, <c>views</c> and an empty value are refused with
    /// code 40000).
    /// </summary>
    public const string OrderByCtr = "ctr";

    public const string OrderByLike = "like";

    /// <summary>
    /// Measured page size ceiling: <c>limit=20</c> answers 20 records, and <c>limit=25</c> is
    /// refused with a validation error, so 20 is the whole fetch budget of one request.
    /// </summary>
    public const int MaxRecordsPerFetch = 20;

    /// <summary>
    /// The site's own default window, and the only date behaviour this source has: the endpoint
    /// filters by a trailing period, not by the run dates the product asks for.
    /// </summary>
    public const int PeriodDays = 30;

    /// <summary>The design's media TTL (Appendix B): a signed mp4 link is worth ten minutes.</summary>
    public const int MediaHintTtlSeconds = 600;

    /// <summary>How many records a truncated page must still parse, or the page is a change (design 4.4).</summary>
    public const double MinimumYield = 0.3;

    /// <summary>
    /// The app chunk that carried the signature salt on 13 December 2026. The site's page
    /// references it by name, so the extractor looks for this prefix first.
    /// </summary>
    public const string AppChunkFileNamePrefix = "_app-";

    /// <summary>How many script files one salt refresh will read before it gives up.</summary>
    public const int MaxBundleChunks = 6;

    /// <summary>
    /// The Creative Center serves these countries for the product's own country list. Design
    /// 4.3 declares "Saudi Arabia and UAE only"; the Egypt question is a product decision, not a
    /// measurement, and it is recorded in the README rather than assumed here.
    /// </summary>
    public static IReadOnlyList<CountryCode> Countries { get; } =
        [CountryCode.SaudiArabia, CountryCode.UnitedArabEmirates];

    /// <summary>The country code the endpoint's own parameter takes (measured: ISO 3166-1 alpha-2).</summary>
    public static string CountryIsoCode(CountryCode country) => country switch
    {
        CountryCode.SaudiArabia => "SA",
        CountryCode.UnitedArabEmirates => "AE",
        CountryCode.Egypt => "EG",
        CountryCode.UnitedStates => "US",
        _ => throw new AdapterNotSupportedException(country),
    };

    /// <summary>
    /// The top-ads list request for one page, composed in one place so the parameter names, the
    /// order and the encoding of an Arabic keyword are decided once (design 5.1, step 2).
    /// </summary>
    public static Uri TopAdsListUrl(CountryCode country, string? keyword, int page)
    {
        if (page < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(page), page, "A page number starts at one.");
        }

        var parameters = new List<string>
        {
            $"{PeriodParameter}={PeriodDays}",
            $"{PageParameter}={page}",
            $"{LimitParameter}={MaxRecordsPerFetch}",
            $"{OrderByParameter}={OrderByCtr}",
            $"{CountryParameter}={CountryIsoCode(country)}",
        };

        // The keyword is always sent, empty included: the capture that proves this URL shape sent
        // it on both requests, and a request whose shape is known is worth more than one saved
        // parameter.
        parameters.Add($"{KeywordParameter}={Uri.EscapeDataString(keyword ?? string.Empty)}");

        return new Uri(BaseAddress, $"{TopAdsListPath}?{string.Join('&', parameters)}");
    }

    /// <summary>
    /// The card's source link: the site's own top-ads page for the country, and for the keyword
    /// when the search had one. The per-ad route this would rather be does not exist: the
    /// measured <c>/detail/{id}</c> and <c>/detail/{vid}</c> shapes both answer 404, and the page
    /// carries no per-ad permalink. A link that resolves to the country's list beats a link that
    /// resolves to nothing.
    /// </summary>
    public static Uri SourceUrl(CountryCode country, string? keyword)
    {
        var query = $"{RegionQueryKey}={CountryIsoCode(country)}";

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            query += $"&{KeywordParameter}={Uri.EscapeDataString(keyword)}";
        }

        return new Uri(BaseAddress, $"{TopAdsPagePath}?{query}");
    }

    /// <summary>The page whose scripts carry the signature salt, with no query of its own.</summary>
    public static Uri SaltPageUrl() => new(BaseAddress, TopAdsPagePath);

    /// <summary>Raised for a country this adapter has no measured coverage for.</summary>
    public sealed class AdapterNotSupportedException : Exception
    {
        public AdapterNotSupportedException(CountryCode country)
            : base($"TikTok has no measured coverage for {country}.") => Country = country;

        public CountryCode Country { get; }
    }
}
