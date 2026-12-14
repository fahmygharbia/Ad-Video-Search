using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using System.Runtime.CompilerServices;
using AdVideoSearch.Infrastructure.Browser;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.Meta;

/// <summary>
/// The Meta Ad Library adapter (design 5.1). Meta is the one source that needs a browser: the
/// first document request answers 403 with a JavaScript challenge, a plain headless Chrome runs
/// it, and the reload is the library. So the adapter asks the browser pool for a session, builds
/// the library URL, reads the document, and parses the relay JSON out of it. It never falls back
/// to a plain HTTP client, because a plain client gets the challenge page and treating that as a
/// result list is the silent failure PRD 5.6 forbids.
/// </summary>
/// <remarks>
/// Two measured facts shape the rest of it. Pagination is refused every time with the platform's
/// rate-limit error (code 1675004), so the adapter declares <c>SupportsPaging = false</c> and never
/// sends a second request; the page it yields carries the platform's own total so the UI can say
/// "30 of 1,073" rather than pretending 30 is everything. And a Meta search returns 24 to 30
/// records, which is the whole fetch budget for one keyword and country.
/// </remarks>
public sealed class MetaAdapter : IAdSourceAdapter
{
    private static readonly SourceCapabilities DeclaredCapabilitiesInstance = new(
        SourceId.Meta,
        SourceSurface.AdLibrary,
        "Meta Ad Library",
        supportsKeyword: true,
        supportsCountry: true,
        supportsDateRangePush: false,
        supportsPaging: false,
        maxRecordsPerFetch: MetaEndpoints.MaxRecordsPerFetch,
        new Dictionary<AdField, FieldAvailability>
        {
            [AdField.AdId] = FieldAvailability.Present,
            [AdField.Title] = FieldAvailability.Sometimes,
            [AdField.BodyText] = FieldAvailability.Present,
            [AdField.ThumbnailUrl] = FieldAvailability.Present,
            [AdField.FirstShown] = FieldAvailability.Present,
            [AdField.LastShown] = FieldAvailability.Sometimes,
            [AdField.IsActive] = FieldAvailability.Present,
            [AdField.Duration] = FieldAvailability.NotAvailable,
            [AdField.LanguageCode] = FieldAvailability.NotAvailable,
            [AdField.Countries] = FieldAvailability.NotAvailable,
            [AdField.Engagement] = FieldAvailability.NotAvailable,
            [AdField.CtaLabel] = FieldAvailability.Present,
            [AdField.DestinationDomain] = FieldAvailability.Present,
        },
        MediaAvailability.DirectFile,
        new SourceRateProfile(requestsPerSecond: 0.25, burst: 2, dailyRequestCeiling: 4_000));

    private readonly IBrowserSessionPool _pool;
    private readonly MetaMediaIndex _media;

    public MetaAdapter(IBrowserSessionPool pool, MetaMediaIndex media)
    {
        _pool = pool ?? throw new ArgumentNullException(nameof(pool));
        _media = media ?? throw new ArgumentNullException(nameof(media));
    }

    /// <summary>The capabilities as declared, for the composition root and the contract tests.</summary>
    public static SourceCapabilities DeclaredCapabilities => DeclaredCapabilitiesInstance;

    public SourceId Source => SourceId.Meta;

    public SourceSurface Surface => SourceSurface.AdLibrary;

    public SourceCapabilities Capabilities => DeclaredCapabilitiesInstance;

    public async IAsyncEnumerable<AdPage> SearchAsync(
        AdQuery query,
        [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);

        var url = MetaEndpoints.SearchUrl(query);

        BrowserDocument document;

        await using (var lease = await AcquireAsync(ct).ConfigureAwait(false))
        {
            document = await FetchAsync(lease.Session, url, ct).ConfigureAwait(false);
        }

        // A rate-limit answer has no echo and no records; naming it first keeps a throttle from
        // being reported as a page change.
        if (MetaEndpoints.IsRateLimitDocument(document.Html)
            && !MetaRelayJson.TryExtract(document.Html, MetaEndpoints.RelaySearchKey, out _))
        {
            throw new AdapterFaultException(
                AdapterFault.Throttled,
                "Meta answered with its rate-limit error instead of a result list.");
        }

        var echo = MetaDocumentEchoParser.TryParse(document.Html);

        AssertEcho(echo, query);

        if (!MetaRelayParser.TryParse(document.Html, out var page))
        {
            throw MetaEndpoints.IsRateLimitDocument(document.Html)
                ? new AdapterFaultException(
                    AdapterFault.Throttled,
                    "Meta answered with its rate-limit error instead of a result list.")
                : new AdapterFaultException(
                    AdapterFault.Changed,
                    "The Meta document no longer carries ad_library_main.search_results_connection.");
        }

        var cards = new List<AdCard>(page.Records.Count);

        foreach (var record in page.Records)
        {
            _media.Record(record);
            cards.Add(MetaCardMapper.ToCard(record));
        }

        AssertParseYield(cards.Count, page);

        // HasMore is false even when the document advertises a cursor: every measured pagination
        // attempt was refused with the rate-limit error, so a second page does not exist to fetch.
        yield return new AdPage(Source, Surface, 0, cards, page.TotalAvailable, HasMore: false);
    }

    /// <summary>
    /// Meta has no per-ad endpoint that M2 measured, and every field a card shows arrives inside
    /// the search document, so a detail call says so rather than guessing (design 4.4).
    /// </summary>
    public Task<AdDetail> GetDetailAsync(AdRef adRef, CancellationToken ct) =>
        throw new AdapterFaultException(
            AdapterFault.NotSupported,
            "Meta serves card detail only inside the search document; there is no per-ad endpoint.");

    /// <summary>
    /// Resolves the file for one ad from the media the last search saw. A video ad carries an mp4
    /// on the platform's video host; an image ad carries a jpeg. The link is signed and expires, so
    /// a hint that has aged out is refused in a sentence that tells the user to search again.
    /// </summary>
    public Task<MediaDescriptor> ResolveMediaAsync(AdRef adRef, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(adRef);

        var adId = MetaCardMapper.AdIdFrom(adRef.InternalKey);

        if (adId is null)
        {
            throw new AdapterFaultException(
                AdapterFault.NotSupported,
                $"'{adRef.InternalKey}' is not a Meta ad reference.");
        }

        if (!_media.TryFind(adId, out var hint))
        {
            throw new AdapterFaultException(
                AdapterFault.NotSupported,
                "This ad's media link is no longer in a recent search window. Search again, then download it.");
        }

        return Task.FromResult(new MediaDescriptor(hint.Url, hint.ContentType, hint.SupportsRange, hint.ExpiresAt));
    }

    private async Task<IBrowserSessionLease> AcquireAsync(CancellationToken ct)
    {
        try
        {
            return await _pool.AcquireAsync(ct).ConfigureAwait(false);
        }
        catch (BrowserFaultException fault)
        {
            throw Map(fault);
        }
    }

    private static async Task<BrowserDocument> FetchAsync(IBrowserSession session, Uri url, CancellationToken ct)
    {
        try
        {
            return await session
                .FetchAsync(new BrowserRequest(url, MetaEndpoints.RelaySearchKey), ct)
                .ConfigureAwait(false);
        }
        catch (BrowserFaultException fault)
        {
            throw Map(fault);
        }
    }

    /// <summary>
    /// The one place the browser's vocabulary becomes the adapter's six faults (design 4.4). A
    /// challenge that never clears, or a document that is not the library, is Blocked; a pool that
    /// could not give a session inside the lease window is a Timeout for this search.
    /// </summary>
    private static AdapterFaultException Map(BrowserFaultException fault)
    {
        ArgumentNullException.ThrowIfNull(fault);

        return fault.Fault switch
        {
            BrowserFault.Blocked => new AdapterFaultException(AdapterFault.Blocked, fault.Message, fault),
            BrowserFault.UnexpectedDocument => new AdapterFaultException(AdapterFault.Blocked, fault.Message, fault),
            BrowserFault.Busy => new AdapterFaultException(AdapterFault.Timeout, fault.Message, fault),
            BrowserFault.Timeout => new AdapterFaultException(AdapterFault.Timeout, fault.Message, fault),
            BrowserFault.ShutDown => new AdapterFaultException(AdapterFault.Upstream, fault.Message, fault),
            _ => fault.StatusCode is 429
                ? new AdapterFaultException(AdapterFault.Throttled, fault.Message, fault)
                : new AdapterFaultException(AdapterFault.Upstream, fault.Message, fault),
        };
    }

    /// <summary>
    /// The country and the keyword the document says it searched for must be the ones we asked
    /// for. A silent fallback to another country is the dangerous failure (PRD 7.2), so a mismatch
    /// is Changed, not a result.
    /// </summary>
    private static void AssertEcho(MetaDocumentEcho? echo, AdQuery query)
    {
        if (echo is null)
        {
            throw new AdapterFaultException(
                AdapterFault.Changed,
                "The Meta document carries no echo of the country and query, so the search cannot be trusted.");
        }

        var expected = MetaEndpoints.CountryIsoCode(query.Country);

        if (echo.Country is not null && !string.Equals(echo.Country, expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new AdapterFaultException(
                AdapterFault.Changed,
                $"Meta answered for {echo.Country} when {expected} was asked for.");
        }

        if (echo.Query is not null && !string.Equals(echo.Query.Trim(), query.Keyword.Value, StringComparison.Ordinal))
        {
            throw new AdapterFaultException(
                AdapterFault.Changed,
                "Meta answered a different keyword than the one that was asked for.");
        }
    }

    /// <summary>
    /// A document whose nodes mostly will not parse is a page change, not a small result set
    /// (design 4.4: parse yield under 30% of expected is Changed).
    /// </summary>
    private static void AssertParseYield(int parsed, MetaSearchPage page)
    {
        var nodes = parsed + page.SkippedNodes;

        if (nodes > 0 && parsed < nodes * 0.3)
        {
            throw new AdapterFaultException(
                AdapterFault.Changed,
                $"Only {parsed} of {nodes} Meta records parsed, which is under the 30% yield floor.");
        }

        if (parsed == 0 && page.TotalAvailable > 0)
        {
            throw new AdapterFaultException(
                AdapterFault.Changed,
                $"Meta reported {page.TotalAvailable} ads but shipped none that could be read.");
        }
    }
}
