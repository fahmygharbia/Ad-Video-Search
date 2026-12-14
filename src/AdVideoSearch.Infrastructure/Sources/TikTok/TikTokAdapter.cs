using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using System.Globalization;
using System.Runtime.CompilerServices;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// The TikTok Creative Center adapter (design 5.4). Plain HTTP with a computed signature: the
/// endpoint needs three headers and answers HTTP 200 for everything, so the body's own code is
/// what decides success, refusal or a rotated signature.
/// </summary>
/// <remarks>
/// What the measurements fixed, and what they left open:
/// <para>
/// The endpoint pages. <c>limit</c> is capped at 20 records (25 is refused), <c>page</c> returns
/// distinct records, and <c>pagination.total_count</c> is the platform's own count, so the adapter
/// declares <c>SupportsPaging = true</c> with a page size of 20 and follows pages until the
/// caller's budget is spent.
/// </para>
/// <para>
/// The endpoint has no run dates and no per-ad route, so <c>SupportsDateRangePush</c> is false and
/// a card's source link is the site's own top-ads page for the country. Media is a real 720p mp4
/// with range support, so <c>MediaAvailability.DirectFile</c> is the truth.
/// </para>
/// </remarks>
public sealed class TikTokAdapter : IAdSourceAdapter
{
    private static readonly SourceCapabilities DeclaredCapabilitiesInstance = new(
        SourceId.TikTok,
        SourceSurface.CreativeCenter,
        "TikTok Creative Center",
        supportsKeyword: true,
        supportsCountry: true,
        supportsDateRangePush: false,
        supportsPaging: true,
        maxRecordsPerFetch: TikTokEndpoints.MaxRecordsPerFetch,
        new Dictionary<AdField, FieldAvailability>
        {
            // Design 4.2 and PRD 5.2: a Creative Center record has no ad id, and the card keys on
            // its media URL instead. The endpoint does send an id on every record; see the README.
            [AdField.AdId] = FieldAvailability.NotAvailable,
            [AdField.Title] = FieldAvailability.Sometimes,
            [AdField.BodyText] = FieldAvailability.NotAvailable,
            [AdField.ThumbnailUrl] = FieldAvailability.Present,
            [AdField.FirstShown] = FieldAvailability.NotAvailable,
            [AdField.LastShown] = FieldAvailability.NotAvailable,
            [AdField.IsActive] = FieldAvailability.NotAvailable,
            [AdField.Duration] = FieldAvailability.Present,
            [AdField.LanguageCode] = FieldAvailability.NotAvailable,
            [AdField.Countries] = FieldAvailability.NotAvailable,
            [AdField.Engagement] = FieldAvailability.NotAvailable,
            [AdField.CtaLabel] = FieldAvailability.NotAvailable,
            [AdField.DestinationDomain] = FieldAvailability.NotAvailable,
        },
        MediaAvailability.DirectFile,
        // Design 7.3 set one request a second because the ceiling was unmeasured. It is measured now:
        // a sustained one request a second was throttled after 15 to 27 requests, so the bucket is
        // half that rate with a small burst. A 150-record search is eight pages, which is about
        // twelve seconds here and still inside the twenty-second per-source deadline.
        new SourceRateProfile(requestsPerSecond: 0.5, burst: 2, dailyRequestCeiling: 4_000),
        TikTokEndpoints.Countries);

    private readonly IUpstreamFetcher _fetcher;
    private readonly TikTokSignatureProvider _signature;
    private readonly TikTokMediaIndex _media;

    public TikTokAdapter(IUpstreamFetcher fetcher, TikTokSignatureProvider signature, TikTokMediaIndex media)
    {
        _fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));
        _signature = signature ?? throw new ArgumentNullException(nameof(signature));
        _media = media ?? throw new ArgumentNullException(nameof(media));
    }

    /// <summary>The capabilities as declared, for the composition root and the contract tests.</summary>
    public static SourceCapabilities DeclaredCapabilities => DeclaredCapabilitiesInstance;

    public SourceId Source => SourceId.TikTok;

    public SourceSurface Surface => SourceSurface.CreativeCenter;

    public SourceCapabilities Capabilities => DeclaredCapabilitiesInstance;

    public async IAsyncEnumerable<AdPage> SearchAsync(
        AdQuery query,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);

        if (!DeclaredCapabilitiesInstance.Countries.Contains(query.Country))
        {
            throw new AdapterFaultException(
                AdapterFault.NotSupported,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "TikTok Creative Center does not cover {0}.",
                    query.Country));
        }

        var fetched = 0;
        var pageIndex = 0;
        var pageNumber = 1;

        while (true)
        {
            ct.ThrowIfCancellationRequested();

            var page = await FetchPageAsync(query, pageNumber, pageIndex, ct).ConfigureAwait(false);

            var cards = new List<AdCard>(page.Ads.Count);

            foreach (var ad in page.Ads)
            {
                if (query.VideoOnly && ad.VideoUrl is null)
                {
                    continue;
                }

                var card = TikTokCardMapper.ToCard(ad, query.Country, query.Keyword.Value);

                _media.Record(card.InternalKey, ad.VideoUrl);
                cards.Add(card);
            }

            fetched += cards.Count;

            var hasMore = page.HasMore && fetched < query.ResultsPerSource;

            yield return new AdPage(Source, Surface, pageIndex, cards, page.TotalCount, hasMore);

            if (!hasMore)
            {
                yield break;
            }

            pageNumber++;
            pageIndex++;
        }
    }

    /// <summary>
    /// TikTok serves every card field inside the list response and publishes no per-record
    /// endpoint that was measured, so a detail call says so rather than guessing (design 4.4).
    /// </summary>
    public Task<AdDetail> GetDetailAsync(AdRef adRef, CancellationToken ct) =>
        throw new AdapterFaultException(
            AdapterFault.NotSupported,
            "TikTok serves card detail only inside the top-ads list; there is no per-record endpoint.");

    /// <summary>
    /// Resolves the mp4 for one card from the media the last search saw. The URL is signed and
    /// expires, so a hint that has aged out is refused in a sentence that tells the user to search
    /// again, and the descriptor carries the expiry so the relay resolves late rather than early.
    /// </summary>
    public Task<MediaDescriptor> ResolveMediaAsync(AdRef adRef, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(adRef);

        if (adRef.Source != Source)
        {
            throw new AdapterFaultException(
                AdapterFault.NotSupported,
                $"{adRef.Source} is not a source this adapter serves.");
        }

        if (!_media.TryFind(adRef.InternalKey, out var hint))
        {
            throw new AdapterFaultException(
                AdapterFault.NotSupported,
                "The TikTok media link has expired. Search again to get a fresh one.");
        }

        return Task.FromResult(new MediaDescriptor(hint.Url, hint.ContentType, hint.SupportsRange, hint.ExpiresAt));
    }

    /// <summary>
    /// One page, with the signature refusal handled where it belongs: refresh the salt once, retry
    /// the same request once, and if it is refused again raise the dedicated fault rather than
    /// returning an empty page (design 5.4, step 4).
    /// </summary>
    private async Task<TikTokTopAdsPage> FetchPageAsync(
        AdQuery query,
        int pageNumber,
        int pageIndex,
        CancellationToken ct)
    {
        var response = await SendAsync(query, pageNumber, pageIndex, ct).ConfigureAwait(false);
        var saltRefreshed = false;

        if (response.Code == TikTokEnvelopeCode.SignatureRejected)
        {
            var refreshed = await _signature.TryRefreshAsync(ct).ConfigureAwait(false);

            if (refreshed is not null)
            {
                saltRefreshed = true;
                response = await SendAsync(query, pageNumber, pageIndex, ct).ConfigureAwait(false);
            }
        }

        if (response.Code == TikTokEnvelopeCode.SignatureRejected)
        {
            throw new TikTokSignatureRejectedException(
                saltRefreshed
                    ? "TikTok refused the request signature again after the salt was refreshed from the site bundle. The signing recipe needs a human."
                    : "TikTok refused the request signature, and no different salt could be read from the site bundle. The signing recipe needs a human.",
                saltRefreshed);
        }

        return EnsurePage(response, pageIndex);
    }

    /// <summary>One request, signed, with the platform's envelope read out of the body.</summary>
    private async Task<TikTokTopAdsResponse> SendAsync(
        AdQuery query,
        int pageNumber,
        int pageIndex,
        CancellationToken ct)
    {
        var url = TikTokEndpoints.TopAdsListUrl(query.Country, query.Keyword.Value, pageNumber);
        var headers = await _signature.HeadersAsync(ct).ConfigureAwait(false);

        var response = await _fetcher
            .SendAsync(
                new UpstreamRequest(
                    Source,
                    Surface,
                    HttpMethod.Get,
                    url,
                    formBody: null,
                    contentType: null,
                    headers),
                ct)
            .ConfigureAwait(false);

        ThrowIfFaulted(response);

        return TikTokTopAdsParser.Parse(response.Body, pageIndex);
    }

    /// <summary>One status, one fault, the same mapping the other adapters use (design 4.4).</summary>
    private static void ThrowIfFaulted(UpstreamResponse response)
    {
        switch (response.StatusCode)
        {
            case 429:
                throw new AdapterFaultException(
                    AdapterFault.Throttled,
                    "TikTok answered 429: the platform asked us to slow down.");

            case 401 or 403:
                throw new AdapterFaultException(
                    AdapterFault.Blocked,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "TikTok answered {0}: the platform is refusing this server.",
                        response.StatusCode));

            case < 200 or >= 300:
                throw new AdapterFaultException(
                    AdapterFault.Upstream,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "TikTok answered {0}.",
                        response.StatusCode));
        }
    }

    /// <summary>The envelope to a page, or the fault the code names.</summary>
    private static TikTokTopAdsPage EnsurePage(TikTokTopAdsResponse response, int pageIndex)
    {
        switch (response.Code)
        {
            case TikTokEnvelopeCode.Ok when response.Page is not null:
                EnsureParseYield(response.Page);

                return response.Page;

            case TikTokEnvelopeCode.Ok:
                throw new AdapterFaultException(
                    AdapterFault.Changed,
                    "TikTok answered OK with no page in the body.");

            case TikTokEnvelopeCode.InvalidRequest:
                throw new AdapterFaultException(
                    AdapterFault.Changed,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "TikTok refused a request parameter: {0}",
                        response.Message));

            case TikTokEnvelopeCode.TooManyRequests:
                throw new AdapterFaultException(
                    AdapterFault.Throttled,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "TikTok answered {0} ({1}): the platform asked us to slow down.",
                        response.RawCode,
                        response.Message));

            default:
                throw new AdapterFaultException(
                    AdapterFault.Upstream,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "TikTok answered an unknown code {0}: {1}",
                        response.RawCode,
                        response.Message));
        }
    }

    /// <summary>
    /// Records arrived but most of them would not parse: that is a page change, not an empty query
    /// (design 4.4, Changed).
    /// </summary>
    private static void EnsureParseYield(TikTokTopAdsPage page)
    {
        if (page.RawRecordCount == 0)
        {
            return;
        }

        var yield = (double)page.Ads.Count / page.RawRecordCount;

        if (yield < TikTokTopAdsParser.MinimumYield)
        {
            throw new AdapterFaultException(
                AdapterFault.Changed,
                string.Format(
                    CultureInfo.InvariantCulture,
                    "TikTok returned {0} records and only {1} parsed ({2:P0}).",
                    page.RawRecordCount,
                    page.Ads.Count,
                    yield));
        }
    }
}
