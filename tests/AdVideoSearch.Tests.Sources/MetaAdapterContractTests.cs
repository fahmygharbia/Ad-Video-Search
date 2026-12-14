using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using System.Reflection;
using AdVideoSearch.Infrastructure.Browser;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;
using AdVideoSearch.Infrastructure.Sources.Meta;
using AdVideoSearch.Tests.Support;
using AdVideoSearch.Tests.Sources.Support;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// The shared adapter contract from design 11.1, run against Meta over the document a real
/// headless Chrome was served on 13 December 2026, plus the behaviours that are Meta's own: one
/// page, never a second request, and a country echo that must match what was asked for.
/// </summary>
public sealed class MetaAdapterContractTests
{
    [Fact]
    public async Task Declares_capabilities_truthfully()
    {
        var adapter = Adapter(MetaFixtures.DocumentHtml);
        var cards = await CardsAsync(adapter);

        Assert.True(adapter.Capabilities.SupportsKeyword);
        Assert.True(adapter.Capabilities.SupportsCountry);
        Assert.False(adapter.Capabilities.SupportsDateRangePush);
        Assert.False(adapter.Capabilities.SupportsPaging);
        Assert.Equal(MetaEndpoints.MaxRecordsPerFetch, adapter.Capabilities.MaxRecordsPerFetch);
        Assert.Equal(MediaAvailability.DirectFile, adapter.Capabilities.Media);

        // Every field declared Present carries a value on every card the fixture holds.
        foreach (var field in new[] { AdField.AdId, AdField.BodyText, AdField.FirstShown, AdField.IsActive, AdField.ThumbnailUrl, AdField.CtaLabel, AdField.DestinationDomain })
        {
            Assert.Equal(FieldAvailability.Present, adapter.Capabilities.Fields[field]);
        }

        Assert.All(cards, card => Assert.False(string.IsNullOrEmpty(card.AdId)));
        Assert.All(cards, card => Assert.False(string.IsNullOrEmpty(card.BodyText)));
        Assert.All(cards, card => Assert.NotNull(card.FirstShown));
        Assert.All(cards, card => Assert.NotNull(card.IsActive));
        Assert.All(cards, card => Assert.False(string.IsNullOrEmpty(card.ThumbnailUrl)));
        Assert.All(cards, card => Assert.False(string.IsNullOrEmpty(card.CtaLabel)));
        Assert.All(cards, card => Assert.False(string.IsNullOrEmpty(card.DestinationDomain)));

        // Every field declared NotAvailable is null rather than a guess.
        Assert.All(cards, card => Assert.Null(card.Duration));
        Assert.All(cards, card => Assert.Null(card.LanguageCode));
        Assert.All(cards, card => Assert.Null(card.Countries));
        Assert.All(cards, card => Assert.Null(card.Engagement));
        Assert.All(cards, card => Assert.Equal(LanguageConfidence.Unknown, card.LanguageConfidence));
    }

    [Fact]
    public async Task Yields_one_page_in_the_platforms_order_with_its_own_total()
    {
        var adapter = Adapter(MetaFixtures.DocumentHtml);
        var pages = await PagesAsync(adapter);

        var page = Assert.Single(pages);

        Assert.Equal(0, page.PageIndex);
        Assert.Equal(30, page.Cards.Count);
        Assert.Equal(296, page.TotalAvailable);

        // The document advertises a cursor, and the adapter still says there is no second page:
        // every measured pagination attempt was refused with the rate-limit error.
        Assert.False(page.HasMore);
        Assert.Equal(MetaFixtures.CarouselAdId, page.Cards[0].AdId);
    }

    [Fact]
    public async Task Never_asks_for_a_second_page()
    {
        var pool = new RecordedBrowserSessionPool().Document(MetaFixtures.DocumentHtml);
        var adapter = new MetaAdapter(pool, new MetaMediaIndex(TimeProvider.System));

        await CardsAsync(adapter);

        Assert.Equal(1, pool.AcquireCount);
        Assert.Single(pool.Requests);
        Assert.DoesNotContain("cursor", pool.Requests[0].Url.Query, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Every_card_has_a_source_url()
    {
        var cards = await CardsAsync(Adapter(MetaFixtures.DocumentHtml));

        Assert.All(cards, card =>
        {
            Assert.True(card.SourceUrl.IsAbsoluteUri);
            Assert.Equal("www.facebook.com", card.SourceUrl.Host);
            Assert.Contains("/ads/library/", card.SourceUrl.AbsolutePath, StringComparison.Ordinal);
            Assert.Contains("id=" + card.AdId, card.SourceUrl.Query, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_search_url_matches_the_captured_request()
    {
        var built = MetaEndpoints.SearchUrl(Query());

        Assert.Equal(MetaFixtures.RequestUrl, built.AbsoluteUri);
    }

    [Fact]
    public void An_arabic_keyword_is_escaped_once()
    {
        var url = MetaEndpoints.SearchUrl(Query(keyword: "أحذية رياضية"));

        Assert.Contains("q=%D8%A3%D8%AD%D8%B0%D9%8A%D8%A9%20%D8%B1%D9%8A%D8%A7%D8%B6%D9%8A%D8%A9", url.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Country_echo_mismatch_raises_changed()
    {
        // A document captured for Egypt, asked for Saudi Arabia: the guard that stops a silent
        // fallback from rendering another country's ads (PRD 7.2).
        var adapter = Adapter(MetaFixtures.DocumentHtml);

        var error = await Assert.ThrowsAsync<AdapterFaultException>(async () =>
        {
            await foreach (var page in adapter.SearchAsync(Query(country: CountryCode.SaudiArabia), TestContext.Current.CancellationToken))
            {
                Assert.Empty(page.Cards);
            }
        });

        Assert.Equal(AdapterFault.Changed, error.Fault);
        Assert.Contains("SA", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_truncated_document_raises_changed()
    {
        var truncated = MetaFixtures.DocumentHtml[..^40_000];
        var adapter = Adapter(truncated);

        var error = await Assert.ThrowsAsync<AdapterFaultException>(async () =>
        {
            await foreach (var page in adapter.SearchAsync(Query(), TestContext.Current.CancellationToken))
            {
                Assert.Empty(page.Cards);
            }
        });

        Assert.Equal(AdapterFault.Changed, error.Fault);
    }

    [Fact]
    public async Task A_rate_limit_document_is_throttled()
    {
        var document = """{"ad_library_main":{"error":{"code":1675004,"message":"rate limited"}}}""";
        var adapter = Adapter(document);

        var error = await Assert.ThrowsAsync<AdapterFaultException>(async () =>
        {
            await foreach (var page in adapter.SearchAsync(Query(), TestContext.Current.CancellationToken))
            {
                Assert.Empty(page.Cards);
            }
        });

        Assert.Equal(AdapterFault.Throttled, error.Fault);
    }

    [Fact]
    public async Task A_challenge_that_never_clears_is_blocked()
    {
        var pool = new RecordedBrowserSessionPool().Fault(BrowserFault.Blocked, "The challenge did not clear.");
        var adapter = new MetaAdapter(pool, new MetaMediaIndex(TimeProvider.System));

        var error = await Assert.ThrowsAsync<AdapterFaultException>(async () =>
        {
            await foreach (var page in adapter.SearchAsync(Query(), TestContext.Current.CancellationToken))
            {
                Assert.Empty(page.Cards);
            }
        });

        Assert.Equal(AdapterFault.Blocked, error.Fault);
    }

    [Fact]
    public async Task A_busy_pool_is_a_timeout_for_this_search()
    {
        var pool = new RecordedBrowserSessionPool().Fault(BrowserFault.Busy, "Both browser sessions were busy.");
        var adapter = new MetaAdapter(pool, new MetaMediaIndex(TimeProvider.System));

        var error = await Assert.ThrowsAsync<AdapterFaultException>(async () =>
        {
            await foreach (var page in adapter.SearchAsync(Query(), TestContext.Current.CancellationToken))
            {
                Assert.Empty(page.Cards);
            }
        });

        Assert.Equal(AdapterFault.Timeout, error.Fault);
    }

    [Fact]
    public async Task Media_descriptor_matches_capability()
    {
        var index = new MetaMediaIndex(TimeProvider.System);
        var adapter = new MetaAdapter(new RecordedBrowserSessionPool().Document(MetaFixtures.DocumentHtml), index);

        await CardsAsync(adapter);

        var descriptor = await adapter.ResolveMediaAsync(
            new AdRef(SourceId.Meta, SourceSurface.AdLibrary, MetaCardMapper.InternalKey(MetaFixtures.VideoAdId)),
            TestContext.Current.CancellationToken);

        Assert.Equal("video/mp4", descriptor.ContentType);
        Assert.True(descriptor.SupportsRange);
        Assert.EndsWith(".mp4", descriptor.Url.AbsolutePath, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(descriptor.ExpiresAt);

        // The DPA record in this capture carries video cards as well as images, so it resolves to
        // the mp4 too: the media follows what the record holds, not what the ad format is.
        var carousel = await adapter.ResolveMediaAsync(
            new AdRef(SourceId.Meta, SourceSurface.AdLibrary, MetaCardMapper.InternalKey(MetaFixtures.CarouselAdId)),
            TestContext.Current.CancellationToken);

        Assert.Equal("video/mp4", carousel.ContentType);
    }

    [Fact]
    public async Task An_image_only_record_resolves_as_a_jpeg()
    {
        // A synthetic document: the recorded capture happens to carry a video for every record.
        var adapter = new MetaAdapter(
            new RecordedBrowserSessionPool().Document(MetaDocuments.Small(2, withVideo: false)),
            new MetaMediaIndex(TimeProvider.System));

        await foreach (var page in adapter.SearchAsync(Query(), TestContext.Current.CancellationToken))
        {
            Assert.Equal(2, page.Cards.Count);
        }

        var descriptor = await adapter.ResolveMediaAsync(
            new AdRef(SourceId.Meta, SourceSurface.AdLibrary, MetaCardMapper.InternalKey("1000")),
            TestContext.Current.CancellationToken);

        Assert.Equal("image/jpeg", descriptor.ContentType);
        Assert.False(descriptor.SupportsRange);
    }

    [Fact]
    public async Task A_media_link_that_aged_out_is_refused_in_a_sentence()
    {
        var index = new MetaMediaIndex(TimeProvider.System);
        var adapter = new MetaAdapter(new RecordedBrowserSessionPool().Document(MetaFixtures.DocumentHtml), index);

        await CardsAsync(adapter);

        var error = await Assert.ThrowsAsync<AdapterFaultException>(() => adapter.ResolveMediaAsync(
            new AdRef(SourceId.Meta, SourceSurface.AdLibrary, MetaCardMapper.InternalKey("999999999999")),
            TestContext.Current.CancellationToken));

        Assert.Equal(AdapterFault.NotSupported, error.Fault);
        Assert.Contains("Search again", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parser_is_pure()
    {
        foreach (var type in new[] { typeof(MetaRelayParser), typeof(MetaRelayJson), typeof(MetaDocumentEchoParser), typeof(MetaCardMapper) })
        {
            Assert.Empty(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.All(method.GetParameters(), parameter => Assert.True(
                    parameter.ParameterType == typeof(string)
                    || parameter.ParameterType == typeof(MetaRecord)
                    || parameter.ParameterType == typeof(MetaSearchPage)
                    || parameter.ParameterType == typeof(int)
                    || parameter.ParameterType.IsByRef,
                    $"{type.Name}.{method.Name} takes {parameter.ParameterType.FullName}"));
            }
        }
    }

    [Fact]
    public void A_record_carries_the_measured_fields()
    {
        Assert.True(MetaRelayParser.TryParse(MetaFixtures.DocumentHtml, out var page));

        var carousel = page.Records.Single(record => record.AdArchiveId == MetaFixtures.CarouselAdId);

        Assert.Equal("WayUp Sports", carousel.PageName);
        Assert.Equal("2169672793359712", carousel.PageId);
        Assert.Equal(new DateTimeOffset(2026, 8, 30, 7, 0, 0, TimeSpan.Zero), carousel.StartDate);
        Assert.True(carousel.IsActive);
        Assert.StartsWith("Up To 60% Off Nike favorites", carousel.Body, StringComparison.Ordinal);
        Assert.Equal("Shop now", carousel.CtaText);
        Assert.Equal("wayupsports.com", carousel.Caption);
        Assert.Equal(7, carousel.CardCount);

        var video = page.Records.Single(record => record.AdArchiveId == MetaFixtures.VideoAdId);

        Assert.True(video.HasVideo);
        Assert.StartsWith("https://video-", video.VideoHdUrl, StringComparison.Ordinal);
        Assert.StartsWith("https://video-", video.VideoSdUrl, StringComparison.Ordinal);
        Assert.StartsWith("Fitness Park", video.PageName, StringComparison.Ordinal);
    }

    [Fact]
    public void The_brace_matcher_survives_a_brace_inside_a_string()
    {
        const string Document = """{"a":{"text":"a } brace","b":2},"after":1}""";

        Assert.True(MetaRelayJson.TryExtract(Document, "a", out var json));
        Assert.Equal("""{"text":"a } brace","b":2}""", json);
    }

    private static MetaAdapter Adapter(string document) =>
        new(new RecordedBrowserSessionPool().Document(document), new MetaMediaIndex(TimeProvider.System));

    private static AdQuery Query(
        string keyword = "nike",
        CountryCode country = CountryCode.Egypt) =>
        new(
            Keyword.Create(keyword),
            country,
            new DateRange(new DateOnly(2026, 9, 14), new DateOnly(2026, 12, 13)),
            ResultsPerSource: 150,
            VideoOnly: true);

    private static async Task<IReadOnlyList<AdCard>> CardsAsync(MetaAdapter adapter) =>
        (await PagesAsync(adapter)).SelectMany(page => page.Cards).ToArray();

    private static async Task<List<AdPage>> PagesAsync(MetaAdapter adapter)
    {
        var pages = new List<AdPage>();

        foreach (var page in await CollectAsync(adapter))
        {
            pages.Add(page);
        }

        return pages;
    }

    private static async Task<List<AdPage>> CollectAsync(MetaAdapter adapter)
    {
        var pages = new List<AdPage>();

        await foreach (var page in adapter.SearchAsync(Query(), TestContext.Current.CancellationToken))
        {
            pages.Add(page);
        }

        return pages;
    }
}
