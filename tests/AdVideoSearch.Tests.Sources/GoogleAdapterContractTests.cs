using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Text.Json.Nodes;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;
using AdVideoSearch.Infrastructure.Sources.Google;
using AdVideoSearch.Infrastructure.Sources.Meta;
using AdVideoSearch.Tests.Support;
using AdVideoSearch.Tests.Sources.Support;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// The shared adapter contract from design 11.1, run against Google over responses captured from
/// the live endpoint on 13 December 2026.
/// </summary>
public sealed class GoogleAdapterContractTests
{
    private static readonly Fixture Page1 = Fixtures.Load("nike-com-page1");
    private static readonly Fixture Page2 = Fixtures.Load("nike-com-page2");
    private static readonly Fixture VideoOnly = Fixtures.Load("nike-com-video-only");
    private static readonly Fixture Suggestions = Fixtures.Load("keyword-nike-suggestions");

    /// <summary>Every adapter in the solution must appear here, which is what replaces M0's guard.</summary>
    public static IReadOnlyList<Type> CoveredAdapters { get; } = [typeof(GoogleAdapter), typeof(MetaAdapter), typeof(AdVideoSearch.Infrastructure.Sources.TikTok.TikTokAdapter)];

    [Fact]
    public async Task Declares_capabilities_truthfully()
    {
        var (adapter, _) = AdapterOverPages();
        var cards = await CardsAsync(adapter);

        Assert.Equal(MediaAvailability.PreviewOnly, adapter.Capabilities.Media);
        Assert.True(adapter.Capabilities.SupportsPaging);
        Assert.Equal(GoogleEndpoints.RecordsPerPage, adapter.Capabilities.MaxRecordsPerFetch);

        // Every field declared Present carries a value on every card.
        foreach (var field in new[] { AdField.AdId, AdField.FirstShown, AdField.LastShown, AdField.DestinationDomain })
        {
            Assert.Equal(FieldAvailability.Present, adapter.Capabilities.Fields[field]);
        }

        Assert.All(cards, card => Assert.False(string.IsNullOrEmpty(card.AdId)));
        Assert.All(cards, card => Assert.NotNull(card.FirstShown));
        Assert.All(cards, card => Assert.NotNull(card.LastShown));
        Assert.All(cards, card => Assert.False(string.IsNullOrEmpty(card.DestinationDomain)));

        // Every field declared NotAvailable is null rather than a guess.
        Assert.All(cards, card => Assert.Null(card.Title));
        Assert.All(cards, card => Assert.Null(card.BodyText));
        Assert.All(cards, card => Assert.Null(card.Duration));
        Assert.All(cards, card => Assert.Null(card.LanguageCode));
        Assert.All(cards, card => Assert.Null(card.Countries));
        Assert.All(cards, card => Assert.Null(card.Engagement));
        Assert.All(cards, card => Assert.Null(card.CtaLabel));
        Assert.All(cards, card => Assert.Null(card.IsActive));
    }

    [Fact]
    public async Task Thumbnail_is_sometimes_present_and_sometimes_absent()
    {
        var (adapter, _) = AdapterOverPages();
        var cards = await CardsAsync(adapter);

        Assert.Contains(cards, card => card.ThumbnailUrl is not null);
        Assert.Contains(cards, card => card.ThumbnailUrl is null);
        Assert.All(
            cards.Where(card => card.ThumbnailUrl is not null),
            card => Assert.StartsWith("https://tpc.googlesyndication.com/", card.ThumbnailUrl!, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Yields_pages_in_source_order()
    {
        var (adapter, fetcher) = AdapterOverPages();
        var pages = await PagesAsync(adapter);

        Assert.Equal(2, pages.Count);
        Assert.Equal(0, pages[0].PageIndex);
        Assert.Equal(1, pages[1].PageIndex);
        Assert.Equal(40, pages[0].Cards.Count);
        Assert.True(pages[0].HasMore);
        Assert.False(pages[1].HasMore);

        // The platform's own order is preserved: the first record of the captured page is first.
        Assert.Equal("CR16542342414883356673", pages[0].Cards[0].AdId);

        // The second call carries the token the first response handed back.
        var creativeRequests = fetcher.Requests.Where(request => request.Url.AbsolutePath == GoogleEndpoints.SearchCreativesPath).ToArray();
        Assert.Equal(2, creativeRequests.Length);
        Assert.DoesNotContain("\"4\"", Decode(creativeRequests[0].FormBody!), StringComparison.Ordinal);
        Assert.Contains("\"4\":\"CgoAP7zmi/DlG4C7EhD1", Decode(creativeRequests[1].FormBody!), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Every_card_has_a_source_url()
    {
        var (adapter, _) = AdapterOverPages();
        var cards = await CardsAsync(adapter);

        Assert.All(cards, card =>
        {
            Assert.True(card.SourceUrl.IsAbsoluteUri);
            Assert.Equal("adstransparency.google.com", card.SourceUrl.Host);
            Assert.Contains("/advertiser/AR", card.SourceUrl.AbsolutePath, StringComparison.Ordinal);
            Assert.Contains("/creative/CR", card.SourceUrl.AbsolutePath, StringComparison.Ordinal);
            Assert.Contains("region=EG", card.SourceUrl.Query, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void A_body_that_is_not_the_response_raises_changed()
    {
        // Google's response carries no country echo, so the contract's country-echo check has
        // nothing to read. The equivalent guard is that an unexpected body is Changed, not an
        // empty result: an HTML error page must never render as "no ads matched".
        var error = Assert.Throws<AdapterFaultException>(
            () => GoogleCreativeParser.ParsePage("<!DOCTYPE html><html><body>429</body></html>", CountryCode.Egypt));

        Assert.Equal(AdapterFault.Changed, error.Fault);
    }

    [Fact]
    public async Task Low_parse_yield_raises_changed()
    {
        var truncated = Truncate(Page1.ResponseBody, keep: 2);
        var fetcher = new RecordedUpstreamFetcher()
            .Enqueue(GoogleEndpoints.SearchSuggestionsPath, Suggestions.ResponseBody)
            .Enqueue(GoogleEndpoints.SearchCreativesPath, truncated);

        var adapter = new GoogleAdapter(fetcher);
        var pages = new List<AdPage>();

        var error = await Assert.ThrowsAsync<AdapterFaultException>(async () =>
        {
            await foreach (var page in adapter.SearchAsync(Query(), TestContext.Current.CancellationToken))
            {
                pages.Add(page);
            }
        });

        Assert.Equal(AdapterFault.Changed, error.Fault);
        Assert.Empty(pages);
    }

    [Fact]
    public async Task Media_descriptor_matches_capability()
    {
        var (adapter, _) = AdapterOverPages();

        var error = await Assert.ThrowsAsync<AdapterFaultException>(
            () => adapter.ResolveMediaAsync(
                new AdRef(SourceId.Google, SourceSurface.TransparencyCenter, "google:CR17026213791227969537"),
                TestContext.Current.CancellationToken));

        Assert.Equal(AdapterFault.NotSupported, error.Fault);
        Assert.Equal(MediaAvailability.PreviewOnly, adapter.Capabilities.Media);
    }

    [Fact]
    public void Parser_is_pure()
    {
        // No HTTP client, no clock, no disk: every public parser method takes strings and value
        // types, and the parser types hold no state.
        foreach (var type in new[] { typeof(GoogleCreativeParser), typeof(GoogleSuggestionsParser), typeof(GoogleThumbnailExtractor) })
        {
            Assert.Empty(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.All(method.GetParameters(), parameter => Assert.True(
                    parameter.ParameterType == typeof(string)
                    || parameter.ParameterType == typeof(CountryCode)
                    || parameter.ParameterType == typeof(int)
                    || parameter.ParameterType == typeof(int?),
                    $"{type.Name}.{method.Name} takes {parameter.ParameterType.Name}"));
            }
        }
    }

    [Fact]
    public void The_search_body_matches_the_captured_request()
    {
        var built = GoogleRequestBuilder.BuildSearchForm(
            GoogleSearchTarget.ForDomain("nike.com"),
            Query(videoOnly: false),
            pageToken: null);

        Assert.Equal(Page1.RequestJson, Decode(built));
    }

    [Fact]
    public void The_video_only_search_asks_for_the_video_format()
    {
        var built = GoogleRequestBuilder.BuildSearchForm(
            GoogleSearchTarget.ForDomain("nike.com"),
            Query(videoOnly: true),
            pageToken: null);

        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(VideoOnly.RequestJson), JsonNode.Parse(Decode(built))),
            Decode(built));
    }

    [Fact]
    public void The_suggestions_body_matches_the_captured_request()
    {
        var built = GoogleRequestBuilder.BuildSuggestionsForm(Keyword.Create("nike"), CountryCode.Egypt);

        Assert.StartsWith("f.req=", built, StringComparison.Ordinal);
        Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(Suggestions.RequestJson), JsonNode.Parse(Decode(built))),
            Decode(built));
    }

    [Fact]
    public void No_served_date_bounds_are_ever_sent()
    {
        // Setting either bound returns zero records, and the site's own client reproduces that.
        var built = Decode(GoogleRequestBuilder.BuildSearchForm(
            GoogleSearchTarget.ForDomain("nike.com"),
            Query(videoOnly: false, from: new DateOnly(2026, 1, 1), to: new DateOnly(2026, 12, 1)),
            pageToken: null));

        Assert.DoesNotContain("\"6\"", built, StringComparison.Ordinal);
        Assert.DoesNotContain("\"7\":17", built, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_throttled_answer_is_the_throttled_fault()
    {
        var fetcher = new RecordedUpstreamFetcher().Enqueue(GoogleEndpoints.SearchSuggestionsPath, string.Empty, 429);
        var adapter = new GoogleAdapter(fetcher);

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
    public async Task A_forbidden_answer_is_the_blocked_fault()
    {
        var fetcher = new RecordedUpstreamFetcher().Enqueue(GoogleEndpoints.SearchSuggestionsPath, string.Empty, 403);
        var adapter = new GoogleAdapter(fetcher);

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
    public void Days_shown_is_parsed_from_the_record()
    {
        var page = GoogleCreativeParser.ParsePage(Page1.ResponseBody, CountryCode.Egypt);
        var first = page.Creatives[0];

        Assert.Equal(498, first.NumServedDays);
        Assert.Equal(new DateOnly(2023, 10, 5), first.FirstShown);
        Assert.Equal(new DateOnly(2026, 12, 13), first.LastShown);
        Assert.Equal(MediaType.Video, first.MediaType);
        Assert.Equal("nike.com", first.Domain);
        Assert.Equal("INITIATIVE MEDIA B.V.", first.AdvertiserName);
    }

    [Fact]
    public void A_video_record_carries_a_preview_loader_and_no_thumbnail()
    {
        var page = GoogleCreativeParser.ParsePage(VideoOnly.ResponseBody, CountryCode.Egypt);

        Assert.NotEmpty(page.Creatives);
        Assert.All(page.Creatives, creative =>
        {
            Assert.Equal(MediaType.Video, creative.MediaType);
            Assert.Null(creative.Thumbnail);
            Assert.NotNull(creative.PreviewLoader);
        });
    }

    [Fact]
    public void The_total_available_is_the_platforms_own_count()
    {
        var page = GoogleCreativeParser.ParsePage(Page1.ResponseBody, CountryCode.Egypt);

        Assert.Equal(76, page.TotalAvailable);
        Assert.NotNull(page.NextPageToken);
    }

    [Fact]
    public async Task A_keyword_resolves_to_advertisers_before_any_creatives_call()
    {
        var (adapter, fetcher) = AdapterOverPages();
        await CardsAsync(adapter);

        Assert.Equal(GoogleEndpoints.SearchSuggestionsPath, fetcher.Requests[0].Url.AbsolutePath);
        Assert.Contains(
            "AR18378488041124659201",
            Decode(fetcher.Requests[1].FormBody!),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Every_adapter_ships_with_its_contract_suite()
    {
        // Every adapter now lives in the infrastructure assembly, so one scan reaches all three.
        var adapters = typeof(GoogleAdapter).Assembly
            .GetTypes()
            .Where(type => !type.IsAbstract && typeof(IAdSourceAdapter).IsAssignableFrom(type))
            .ToArray();

        Assert.All(adapters, adapter => Assert.Contains(adapter, CoveredAdapters));
    }

    private static (GoogleAdapter Adapter, RecordedUpstreamFetcher Fetcher) AdapterOverPages()
    {
        var fetcher = new RecordedUpstreamFetcher()
            .Enqueue(GoogleEndpoints.SearchSuggestionsPath, Suggestions.ResponseBody)
            .Enqueue(GoogleEndpoints.SearchCreativesPath, Page1.ResponseBody)
            .Enqueue(GoogleEndpoints.SearchCreativesPath, Page2.ResponseBody);

        return (new GoogleAdapter(fetcher), fetcher);
    }

    private static AdQuery Query(
        bool videoOnly = false,
        DateOnly? from = null,
        DateOnly? to = null) =>
        new(
            Keyword.Create("nike"),
            CountryCode.Egypt,
            new DateRange(from ?? new DateOnly(2026, 9, 14), to ?? new DateOnly(2026, 12, 13)),
            ResultsPerSource: 150,
            videoOnly);

    private static async Task<IReadOnlyList<AdCard>> CardsAsync(GoogleAdapter adapter) =>
        (await PagesAsync(adapter)).SelectMany(page => page.Cards).ToArray();

    private static async Task<List<AdPage>> PagesAsync(GoogleAdapter adapter)
    {
        var pages = new List<AdPage>();

        await foreach (var page in adapter.SearchAsync(Query(), TestContext.Current.CancellationToken))
        {
            pages.Add(page);
        }

        return pages;
    }

    private static string Decode(string form) =>
        form.StartsWith("f.req=", StringComparison.Ordinal) ? Uri.UnescapeDataString(form["f.req=".Length..]) : form;

    /// <summary>Keeps the first records of a captured page and drops the rest, to break the yield.</summary>
    private static string Truncate(string body, int keep)
    {
        var root = JsonNode.Parse(body)!.AsObject();
        var records = root[GoogleFieldMap.Response.Creative.ToString(CultureInfo.InvariantCulture)]!.AsArray();
        var kept = new JsonArray();

        for (var index = 0; index < records.Count && index < keep; index++)
        {
            kept.Add(records[index]!.DeepClone());
        }

        // Twenty records that will not parse, two that will: a yield far under the threshold.
        for (var index = 0; index < 20; index++)
        {
            kept.Add(new JsonObject { ["4"] = JsonValue.Create(1) });
        }

        root[GoogleFieldMap.Response.Creative.ToString(CultureInfo.InvariantCulture)] = kept;

        return root.ToJsonString();
    }
}
