using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using System.Globalization;
using System.Runtime.CompilerServices;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.Google;

/// <summary>
/// The Google Ads Transparency Center adapter (design 5.3). Plain HTTP, no browser: a
/// form-encoded f.req body, 40 records a page, a next-page token, and a thumbnail that arrives as
/// an HTML fragment.
/// </summary>
/// <remarks>
/// One measured fact changes the shape of the search. The creatives RPC has no working text
/// search: adTextKeyword and candidateNameKeyword both return an empty response, and the site's
/// own client searches by advertiser or by domain. A keyword therefore resolves through the
/// suggestion RPC to advertiser ids, and falls back to the first suggested domain when the
/// platform offers no advertiser. Serving date bounds are never sent, because setting them
/// returns zero records.
/// </remarks>
public sealed class GoogleAdapter : IAdSourceAdapter
{
    private static readonly SourceCapabilities DeclaredCapabilitiesInstance = new(
        SourceId.Google,
        SourceSurface.TransparencyCenter,
        "Google Ads Transparency Center",
        supportsKeyword: true,
        supportsCountry: true,
        supportsDateRangePush: false,
        supportsPaging: true,
        maxRecordsPerFetch: GoogleEndpoints.RecordsPerPage,
        new Dictionary<AdField, FieldAvailability>
        {
            [AdField.AdId] = FieldAvailability.Present,
            [AdField.Title] = FieldAvailability.NotAvailable,
            [AdField.BodyText] = FieldAvailability.NotAvailable,
            [AdField.ThumbnailUrl] = FieldAvailability.Sometimes,
            [AdField.FirstShown] = FieldAvailability.Present,
            [AdField.LastShown] = FieldAvailability.Present,
            [AdField.IsActive] = FieldAvailability.NotAvailable,
            [AdField.Duration] = FieldAvailability.NotAvailable,
            [AdField.LanguageCode] = FieldAvailability.NotAvailable,
            [AdField.Countries] = FieldAvailability.NotAvailable,
            [AdField.Engagement] = FieldAvailability.NotAvailable,
            [AdField.CtaLabel] = FieldAvailability.NotAvailable,
            [AdField.DestinationDomain] = FieldAvailability.Present,
        },
        MediaAvailability.PreviewOnly,
        new SourceRateProfile(requestsPerSecond: 1, burst: 4, dailyRequestCeiling: 8_000));

    /// <summary>
    /// The capabilities as declared, available without an adapter instance so the composition root
    /// can build the fetcher's rate policy before the adapter that needs the fetcher exists.
    /// </summary>
    public static SourceCapabilities DeclaredCapabilities => DeclaredCapabilitiesInstance;

    private readonly IUpstreamFetcher _fetcher;

    public GoogleAdapter(IUpstreamFetcher fetcher) =>
        _fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));

    public SourceId Source => SourceId.Google;

    public SourceSurface Surface => SourceSurface.TransparencyCenter;

    public SourceCapabilities Capabilities => DeclaredCapabilitiesInstance;

    public async IAsyncEnumerable<AdPage> SearchAsync(
        AdQuery query,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);

        var target = await ResolveTargetAsync(query, ct).ConfigureAwait(false);

        if (target is null)
        {
            yield return new AdPage(Source, Surface, 0, [], TotalAvailable: 0, HasMore: false);
            yield break;
        }

        var pageIndex = 0;
        var fetched = 0;
        string? pageToken = null;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            var response = await SendAsync(
                GoogleEndpoints.SearchCreativesPath,
                GoogleRequestBuilder.BuildSearchForm(target, query, pageToken),
                query.Country,
                ct).ConfigureAwait(false);

            var page = GoogleCreativeParser.ParsePage(response.Body, query.Country);
            EnsureParseYield(page);

            var cards = page.Creatives.Select(ToCard).ToArray();
            fetched += cards.Length;

            var hasMore = !string.IsNullOrEmpty(page.NextPageToken) && fetched < query.ResultsPerSource;

            yield return new AdPage(Source, Surface, pageIndex, cards, page.TotalAvailable, hasMore);

            if (!hasMore)
            {
                yield break;
            }

            pageToken = page.NextPageToken;
            pageIndex++;
        }
    }

    /// <summary>
    /// Google has no per-creative endpoint: every field M1 shows arrives inside the search
    /// response, so a detail call cannot be served and says so (design 4.4, NotSupported).
    /// </summary>
    public Task<AdDetail> GetDetailAsync(AdRef adRef, CancellationToken ct) =>
        throw new AdapterFaultException(
            AdapterFault.NotSupported,
            "Google serves card detail only inside the search response; there is no per-creative endpoint.");

    /// <summary>
    /// Video ads have no file, only a JavaScript preview loader (measured), so the source
    /// declares PreviewOnly and refuses to resolve media (design 5.3, step 5).
    /// </summary>
    public Task<MediaDescriptor> ResolveMediaAsync(AdRef adRef, CancellationToken ct) =>
        throw new AdapterFaultException(
            AdapterFault.NotSupported,
            "Google video ads have no downloadable file: the platform serves a preview loader only.");

    /// <summary>
    /// A keyword becomes the advertisers (or the domain) the platform itself suggests. Null means
    /// the platform offered nothing, which is an honest empty result rather than a failure.
    /// </summary>
    private async Task<GoogleSearchTarget?> ResolveTargetAsync(AdQuery query, CancellationToken ct)
    {
        var response = await SendAsync(
            GoogleEndpoints.SearchSuggestionsPath,
            GoogleRequestBuilder.BuildSuggestionsForm(query.Keyword, query.Country),
            query.Country,
            ct).ConfigureAwait(false);

        var suggestions = GoogleSuggestionsParser.Parse(response.Body);

        if (suggestions.Advertisers.Count > 0)
        {
            return GoogleSearchTarget.ForAdvertisers(suggestions.Advertisers.Select(advertiser => advertiser.Id));
        }

        return suggestions.Domains.Count > 0
            ? GoogleSearchTarget.ForDomain(suggestions.Domains[0])
            : null;
    }

    private async Task<UpstreamResponse> SendAsync(
        string path,
        string formBody,
        CountryCode country,
        CancellationToken ct)
    {
        Uri url;
        try
        {
            url = GoogleRequestBuilder.Url(path, country);
        }
        catch (GoogleEndpoints.AdapterNotSupportedException error)
        {
            throw new AdapterFaultException(AdapterFault.NotSupported, error.Message, error);
        }

        var response = await _fetcher
            .SendAsync(
                new UpstreamRequest(
                    Source,
                    Surface,
                    HttpMethod.Post,
                    url,
                    formBody,
                    GoogleEndpoints.FormContentType,
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        [GoogleEndpoints.SameDomainHeader] = "1",
                    }),
                ct)
            .ConfigureAwait(false);

        ThrowIfFaulted(response);

        return response;
    }

    /// <summary>One status, one fault (design 4.4).</summary>
    private static void ThrowIfFaulted(UpstreamResponse response)
    {
        switch (response.StatusCode)
        {
            case 429:
                throw new AdapterFaultException(
                    AdapterFault.Throttled,
                    "Google answered 429: the platform asked us to slow down.");

            case 401 or 403:
                throw new AdapterFaultException(
                    AdapterFault.Blocked,
                    $"Google answered {response.StatusCode}: the platform is refusing this server.");

            case >= 500:
                throw new AdapterFaultException(
                    AdapterFault.Upstream,
                    $"Google answered {response.StatusCode.ToString(CultureInfo.InvariantCulture)}.");

            case < 200 or >= 300:
                throw new AdapterFaultException(
                    AdapterFault.Upstream,
                    $"Google answered {response.StatusCode.ToString(CultureInfo.InvariantCulture)}.");
        }
    }

    /// <summary>
    /// Records arrived but most of them would not parse: that is a page change, not an empty
    /// query (design 4.4, Changed).
    /// </summary>
    private static void EnsureParseYield(GoogleSearchPage page)
    {
        if (page.RawRecordCount == 0)
        {
            return;
        }

        var yield = (double)page.Creatives.Count / page.RawRecordCount;

        if (yield < GoogleCreativeParser.MinimumYield)
        {
            throw new AdapterFaultException(
                AdapterFault.Changed,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "Google returned {0} records and only {1} parsed ({2:P0}).",
                    page.RawRecordCount,
                    page.Creatives.Count,
                    yield));
        }
    }

    private AdCard ToCard(GoogleCreative creative) => new(
        SourceId.Google,
        SourceSurface.TransparencyCenter,
        creative.CreativeId,
        string.IsNullOrWhiteSpace(creative.AdvertiserName) ? creative.AdvertiserId : creative.AdvertiserName,
        !creative.AdvertiserUnverified,
        Title: null,
        BodyText: null,
        ThumbnailUrl: creative.Thumbnail?.ToString(),
        creative.MediaType,
        creative.FirstShown,
        creative.LastShown,
        IsActive: null,
        Duration: null,
        LanguageCode: null,
        LanguageConfidence.Unknown,
        Countries: null,
        Engagement: null,
        CtaLabel: null,
        DestinationDomain: creative.Domain,
        creative.SourceUrl,
        $"google:{creative.CreativeId}");
}
