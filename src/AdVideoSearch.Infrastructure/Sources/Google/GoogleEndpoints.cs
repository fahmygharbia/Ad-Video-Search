using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Sources.Google;

/// <summary>
/// Every host, path, header name and measured constant for the Google Ads Transparency Center
/// lives here and nowhere else (design 4.5, step 2). The field numbers are the request and
/// response map recorded from the live endpoint on 13 December 2026; the fixture tests assert
/// them against captured bodies, so a shape change fails one test instead of corrupting one
/// field.
/// </summary>
public static class GoogleEndpoints
{
    /// <summary>
    /// The hosts Google serves creative images from. They live here because this is the one place a
    /// provider host name is allowed to appear (design 4.5, step 2); the API's image proxy reads
    /// this list and refuses any other host, so the browser never contacts a platform CDN
    /// (PRD 5.2, 5.5).
    /// </summary>
    public static IReadOnlyList<string> ThumbnailHostSuffixes { get; } =
    [
        "googleusercontent.com",
        "googlesyndication.com",
    ];

    public static readonly Uri BaseAddress = new("https://adstransparency.google.com/", UriKind.Absolute);

    /// <summary>The creatives search RPC (measured: POST, form-encoded f.req, no cookie, no token).</summary>
    public const string SearchCreativesPath = "/anji/_/rpc/SearchService/SearchCreatives";

    /// <summary>The advertiser and domain suggestion RPC, the only measured way in from a keyword.</summary>
    public const string SearchSuggestionsPath = "/anji/_/rpc/SearchService/SearchSuggestions";

    /// <summary>The one form field the RPC reads.</summary>
    public const string FormField = "f.req";

    public const string FormContentType = "application/x-www-form-urlencoded;charset=UTF-8";

    public const string SameDomainHeader = "X-Same-Domain";

    /// <summary>Creative detail page: /advertiser/{advertiserId}/creative/{creativeId}?region={cc}.</summary>
    public const string CreativePathFormat = "/advertiser/{0}/creative/{1}";

    public const string RegionQueryKey = "region";

    /// <summary>Measured page size: 40 records per page, with a next-page token.</summary>
    public const int RecordsPerPage = 40;

    /// <summary>How many advertiser suggestions one keyword resolution asks for.</summary>
    public const int AdvertiserSuggestions = 10;

    /// <summary>
    /// The requestContext the site's own client sends on every creatives call: reportType 1,
    /// userAge 0, and 2840 (the United States geo id) as the context's own region.
    /// </summary>
    public const int ReportType = 1;

    public const int ContextGeoCriteriaId = 2840;

    /// <summary>
    /// The geo criteria id per country, taken from the country table the site ships in its page
    /// data and confirmed against a live search for Egypt.
    /// </summary>
    public static int GeoCriteriaId(CountryCode country) => country switch
    {
        CountryCode.Egypt => 2818,
        CountryCode.SaudiArabia => 2682,
        CountryCode.UnitedArabEmirates => 2784,
        CountryCode.UnitedStates => 2840,
        _ => throw new AdapterNotSupportedException(country),
    };

    /// <summary>The region code the site puts in its URLs and in the region query string.</summary>
    public static string RegionCode(CountryCode country) => country switch
    {
        CountryCode.Egypt => "EG",
        CountryCode.SaudiArabia => "SA",
        CountryCode.UnitedArabEmirates => "AE",
        CountryCode.UnitedStates => "US",
        _ => throw new AdapterNotSupportedException(country),
    };

    /// <summary>Raised for a country the adapter has no measured geo id for.</summary>
    public sealed class AdapterNotSupportedException : Exception
    {
        public AdapterNotSupportedException(CountryCode country)
            : base($"Google has no measured geo criteria id for {country}.") => Country = country;

        public CountryCode Country { get; }
    }
}
