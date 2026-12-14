using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;
using AdVideoSearch.Tests.Support;
using AdVideoSearch.Infrastructure.Sources.TikTok;
using AdVideoSearch.Tests.Sources.Support;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// The shared adapter contract (design 11.1) run against TikTok over responses captured from the
/// live endpoint on 13 December 2026, plus the parts only this source has: a computed signature, a
/// salt that rotates, and an endpoint that answers HTTP 200 for every outcome.
/// </summary>
public sealed class TikTokAdapterContractTests
{
    private const string Salt = "A7B&9z#1G6$2K@8M!3";
    private const string WebId = "webid-7f3c1a9e";

    private static readonly TikTokFixture Coffee = TikTokFixtures.Load(TikTokFixtures.CoffeeSaudiArabia);
    private static readonly TikTokFixture Page1 = TikTokFixtures.Load(TikTokFixtures.TopAdsSaudiArabiaPage1);
    private static readonly TikTokFixture Page2 = TikTokFixtures.Load(TikTokFixtures.TopAdsSaudiArabiaPage2);
    private static readonly TikTokFixture Emirates = TikTokFixtures.Load(TikTokFixtures.CoffeeUnitedArabEmirates);
    private static readonly TikTokFixture Egypt = TikTokFixtures.Load(TikTokFixtures.CoffeeEgypt);
    private static readonly TikTokFixture Rejected = TikTokFixtures.Load(TikTokFixtures.SignatureRejected);
    private static readonly TikTokFixture LimitRejected = TikTokFixtures.Load(TikTokFixtures.LimitRejected);
    private static readonly TikTokFixture TooManyRequests = TikTokFixtures.Load(TikTokFixtures.TooManyRequests);

    [Fact]
    public async Task Declares_capabilities_truthfully()
    {
        var (adapter, _) = AdapterOver(Coffee, Emirates, Egypt);
        var cards = await CardsAsync(adapter);

        Assert.Equal(MediaAvailability.DirectFile, adapter.Capabilities.Media);
        Assert.True(adapter.Capabilities.SupportsKeyword);
        Assert.True(adapter.Capabilities.SupportsCountry);
        Assert.False(adapter.Capabilities.SupportsDateRangePush);
        Assert.True(adapter.Capabilities.SupportsPaging);
        Assert.Equal(TikTokEndpoints.MaxRecordsPerFetch, adapter.Capabilities.MaxRecordsPerFetch);
        Assert.Equal([CountryCode.SaudiArabia, CountryCode.UnitedArabEmirates], adapter.Capabilities.Countries);

        // Every field declared Present carries a value on every card.
        Assert.All(cards, card => Assert.False(string.IsNullOrEmpty(card.ThumbnailUrl)));
        Assert.All(cards, card => Assert.NotNull(card.Duration));

        // Every field declared NotAvailable is null rather than a guess, including the ad id the
        // endpoint does send (design 4.2: a Creative Center card has none).
        Assert.All(cards, card => Assert.Null(card.AdId));
        Assert.All(cards, card => Assert.Null(card.FirstShown));
        Assert.All(cards, card => Assert.Null(card.LastShown));
        Assert.All(cards, card => Assert.Null(card.IsActive));
        Assert.All(cards, card => Assert.Null(card.BodyText));
        Assert.All(cards, card => Assert.Null(card.LanguageCode));
        Assert.All(cards, card => Assert.Null(card.Countries));
        Assert.All(cards, card => Assert.Null(card.Engagement));
        Assert.All(cards, card => Assert.Null(card.CtaLabel));
        Assert.All(cards, card => Assert.Null(card.DestinationDomain));
    }

    [Fact]
    public async Task Title_is_sometimes_present_and_sometimes_absent()
    {
        // Measured: 47 of 48 records carried a title, so the map says Sometimes and the card keeps
        // the null rather than showing an empty string.
        var (adapter, _) = AdapterOver(Page1, Page2);
        var cards = (await PagesAsync(adapter, resultsPerSource: 40)).SelectMany(page => page.Cards).ToArray();

        Assert.Contains(cards, card => card.Title is not null);
        Assert.All(cards, card => Assert.NotEqual(string.Empty, card.Title));
    }

    [Fact]
    public async Task Yields_pages_in_source_order()
    {
        var (adapter, fetcher) = AdapterOver(Page1, Page2);
        var pages = await PagesAsync(adapter, resultsPerSource: 40);

        Assert.Equal(2, pages.Count);
        Assert.Equal(0, pages[0].PageIndex);
        Assert.Equal(1, pages[1].PageIndex);
        Assert.Equal(20, pages[0].Cards.Count);
        Assert.True(pages[0].HasMore);

        // The platform's own count for the query, not the page size.
        Assert.Equal(221, pages[0].TotalAvailable);

        // The platform's order is preserved: the first record of the captured page is first.
        Assert.Equal("7706906278090915861", TikTokTopAdsParser
            .Parse(Page1.ResponseBody, 0).Page!.Ads[0].MaterialId);

        // Page two is a different set of records, asked for by number.
        Assert.Empty(pages[0].Cards.Select(card => card.InternalKey).Intersect(pages[1].Cards.Select(card => card.InternalKey)));
        Assert.Equal(2, fetcher.Requests.Count);
        Assert.Contains($"{TikTokEndpoints.PageParameter}=2", fetcher.Requests[1].Url.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Paging_stops_at_the_callers_budget()
    {
        var (adapter, fetcher) = AdapterOver(Page1, Page2);
        var pages = await PagesAsync(adapter, resultsPerSource: 25);

        Assert.Equal(2, pages.Count);
        Assert.False(pages[1].HasMore);
        Assert.Equal(2, fetcher.Requests.Count);
    }

    [Fact]
    public async Task Every_card_has_a_source_url()
    {
        var (adapter, _) = AdapterOver(Coffee);
        var cards = await CardsAsync(adapter);

        Assert.All(cards, card =>
        {
            Assert.True(card.SourceUrl.IsAbsoluteUri);
            Assert.Equal("ads.tiktok.com", card.SourceUrl.Host);
            Assert.Contains("region=SA", card.SourceUrl.Query, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task A_card_is_keyed_by_its_media_url_and_never_by_the_id_the_endpoint_sends()
    {
        var (adapter, _) = AdapterOver(Coffee);
        var cards = await CardsAsync(adapter);
        var page = TikTokTopAdsParser.Parse(Coffee.ResponseBody, 0).Page!;

        Assert.Equal(page.Ads.Count, cards.Count);
        Assert.All(cards, card =>
        {
            Assert.Null(card.AdId);
            Assert.StartsWith(TikTokCardMapper.InternalKeyPrefix, card.InternalKey, StringComparison.Ordinal);
            Assert.Equal(
                TikTokCardMapper.InternalKeyPrefix.Length + TikTokCardMapper.InternalKeyHashLength,
                card.InternalKey.Length);
        });

        // The record's own id is parsed and carried on the record, and it is not the card's key.
        Assert.All(page.Ads, ad => Assert.False(string.IsNullOrEmpty(ad.MaterialId)));
        Assert.DoesNotContain(cards, card => card.InternalKey.Contains(page.Ads[0].MaterialId, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_refused_signature_is_the_dedicated_fault_and_never_an_empty_page()
    {
        var (adapter, fetcher) = AdapterOver(SaltConfiguredOnly(), Rejected);
        var pages = new List<AdPage>();

        var error = await Assert.ThrowsAsync<TikTokSignatureRejectedException>(async () =>
        {
            await foreach (var page in adapter.SearchAsync(Query(), TestContext.Current.CancellationToken))
            {
                pages.Add(page);
            }
        });

        Assert.Equal(AdapterFault.Changed, error.Fault);
        Assert.False(error.SaltRefreshed);
        Assert.Empty(pages);

        // No salt refresh was possible, so the request was not repeated: one call, one fault.
        Assert.Single(fetcher.Requests);
    }

    [Fact]
    public async Task A_refused_signature_refreshes_the_salt_once_and_retries_once()
    {
        var bundle = SaltBundleWith("Z9Y&8x#7W$6V@5U!4");
        var fetcher = new RecordedUpstreamFetcher()
            .Enqueue(TikTokEndpoints.TopAdsListPath, Rejected.ResponseBody)
            .Enqueue(TikTokEndpoints.TopAdsListPath, Coffee.ResponseBody)
            .Enqueue(TikTokEndpoints.SaltPageUrl().AbsolutePath, SaltPageWith("https://sf16-website.example.test/chunks/_app-abc123.js"))
            .Enqueue("/chunks/_app-abc123.js", bundle);

        var adapter = new TikTokAdapter(fetcher, Signature(fetcher, new TikTokOptions { Salt = Salt, WebId = WebId }), new TikTokMediaIndex(TimeProvider.System));
        var pages = await PagesAsync(adapter);

        Assert.Single(pages);
        Assert.NotEmpty(pages[0].Cards);

        // The retry is signed with the salt read from the bundle, not with the configured one.
        var listRequests = fetcher.Requests
            .Where(request => request.Url.AbsolutePath == TikTokEndpoints.TopAdsListPath)
            .ToArray();

        Assert.Equal(2, listRequests.Length);
        Assert.NotEqual(
            listRequests[0].Headers[TikTokEndpoints.UserSignHeader],
            listRequests[1].Headers[TikTokEndpoints.UserSignHeader]);
        Assert.Equal(
            TikTokSignature.Compute("Z9Y&8x#7W$6V@5U!4", WebId, listRequests[1].Headers[TikTokEndpoints.TimestampHeader]),
            listRequests[1].Headers[TikTokEndpoints.UserSignHeader]);
    }

    [Fact]
    public void A_refused_parameter_is_a_change()
    {
        var response = TikTokTopAdsParser.Parse(LimitRejected.ResponseBody, 0);

        Assert.Equal(TikTokEnvelopeCode.InvalidRequest, response.Code);
        Assert.Null(response.Page);
        Assert.Contains("Limit", response.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_platforms_own_too_many_requests_answer_is_the_throttled_fault()
    {
        var (adapter, fetcher) = AdapterOver(TooManyRequests);

        var error = await Assert.ThrowsAsync<AdapterFaultException>(() => PagesAsync(adapter));

        // Measured: {"code":40100,"msg":"too many requests"} on HTTP 200. It is a throttle, the
        // same fault an HTTP 429 raises, and it is never rendered as an empty result.
        Assert.Equal(AdapterFault.Throttled, error.Fault);
        Assert.Contains("too many requests", error.Message, StringComparison.Ordinal);
        Assert.Single(fetcher.Requests);
    }

    [Fact]
    public async Task An_unknown_platform_code_is_an_upstream_fault()
    {
        var (adapter, _) = AdapterOver("""{"code":99999,"msg":"who knows"}""");

        var error = await Assert.ThrowsAsync<AdapterFaultException>(() => PagesAsync(adapter));

        Assert.Equal(AdapterFault.Upstream, error.Fault);
        Assert.Contains("99999", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_body_that_is_not_the_envelope_is_a_change()
    {
        var error = Assert.Throws<AdapterFaultException>(
            () => TikTokTopAdsParser.Parse("<!DOCTYPE html><html><body>502</body></html>", 0));

        Assert.Equal(AdapterFault.Changed, error.Fault);
    }

    [Fact]
    public async Task Low_parse_yield_is_a_change()
    {
        var (adapter, _) = AdapterOver(Truncate(Page1.ResponseBody, keep: 2));

        var error = await Assert.ThrowsAsync<AdapterFaultException>(() => PagesAsync(adapter));

        Assert.Equal(AdapterFault.Changed, error.Fault);
    }

    [Fact]
    public async Task A_throttled_answer_is_the_throttled_fault()
    {
        var fetcher = new RecordedUpstreamFetcher().Enqueue(TikTokEndpoints.TopAdsListPath, string.Empty, 429);
        var adapter = new TikTokAdapter(fetcher, SignatureFor(fetcher), new TikTokMediaIndex(TimeProvider.System));

        var error = await Assert.ThrowsAsync<AdapterFaultException>(() => PagesAsync(adapter));

        Assert.Equal(AdapterFault.Throttled, error.Fault);
    }

    [Fact]
    public async Task A_forbidden_answer_is_the_blocked_fault()
    {
        var fetcher = new RecordedUpstreamFetcher().Enqueue(TikTokEndpoints.TopAdsListPath, string.Empty, 403);
        var adapter = new TikTokAdapter(fetcher, SignatureFor(fetcher), new TikTokMediaIndex(TimeProvider.System));

        var error = await Assert.ThrowsAsync<AdapterFaultException>(() => PagesAsync(adapter));

        Assert.Equal(AdapterFault.Blocked, error.Fault);
    }

    [Fact]
    public async Task A_country_the_source_does_not_cover_is_not_supported()
    {
        var (adapter, _) = AdapterOver(SaltConfiguredOnly());
        var query = Query(country: CountryCode.Egypt);

        var error = await Assert.ThrowsAsync<AdapterFaultException>(async () =>
        {
            await foreach (var _ in adapter.SearchAsync(query, TestContext.Current.CancellationToken))
            {
            }
        });

        Assert.Equal(AdapterFault.NotSupported, error.Fault);
        Assert.Contains("Egypt", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Media_descriptor_matches_capability()
    {
        var (adapter, _) = AdapterOver(Coffee);
        var cards = await CardsAsync(adapter);

        var descriptor = await adapter.ResolveMediaAsync(
            new AdRef(SourceId.TikTok, SourceSurface.CreativeCenter, cards[0].InternalKey),
            TestContext.Current.CancellationToken);

        Assert.True(descriptor.Url.IsAbsoluteUri);
        Assert.Equal("https", descriptor.Url.Scheme);
        Assert.Equal("video/mp4", descriptor.ContentType);
        Assert.True(descriptor.SupportsRange);
        Assert.NotNull(descriptor.ExpiresAt);
        Assert.Equal(MediaAvailability.DirectFile, adapter.Capabilities.Media);
    }

    [Fact]
    public async Task A_media_link_that_was_never_seen_is_refused_in_a_sentence()
    {
        var (adapter, _) = AdapterOver(SaltConfiguredOnly());

        var error = await Assert.ThrowsAsync<AdapterFaultException>(
            () => adapter.ResolveMediaAsync(
                new AdRef(SourceId.TikTok, SourceSurface.CreativeCenter, "tiktok:cc:0000000000000000"),
                TestContext.Current.CancellationToken));

        Assert.Equal(AdapterFault.NotSupported, error.Fault);
        Assert.Contains("Search again", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_list_url_matches_the_captured_request()
    {
        var built = TikTokEndpoints.TopAdsListUrl(CountryCode.SaudiArabia, "coffee", page: 1);

        AssertSameParameters(Coffee.RequestUrl, built);
    }

    [Fact]
    public void The_page_two_url_matches_the_captured_request()
    {
        var built = TikTokEndpoints.TopAdsListUrl(CountryCode.SaudiArabia, string.Empty, page: 2);

        AssertSameParameters(Page2.RequestUrl, built);
        Assert.Equal("2", Parameter(built, TikTokEndpoints.PageParameter));
        Assert.Equal(string.Empty, Parameter(built, TikTokEndpoints.KeywordParameter));
    }

    [Fact]
    public void An_arabic_keyword_is_encoded_once()
    {
        var built = TikTokEndpoints.TopAdsListUrl(CountryCode.SaudiArabia, "قهوة", page: 1);

        Assert.Contains("keyword=%D9%82%D9%87%D9%88%D8%A9", built.Query, StringComparison.Ordinal);
    }

    [Fact]
    public void The_signature_matches_the_measured_answer()
    {
        // The value this build's recipe produced for a request the live endpoint accepted on
        // 13 December 2026: salt A7B&9z#1G6$2K@8M!3, web-id webid-7f3c1a9e, timestamp 1797189791.
        var signature = TikTokSignature.Compute(Salt, WebId, "1797189791");

        Assert.Equal("23e7c1d031967719", signature);
        Assert.Equal(TikTokSignature.SignatureLength, signature.Length);
    }

    [Fact]
    public void A_different_timestamp_gives_a_different_signature()
    {
        Assert.NotEqual(
            TikTokSignature.Compute(Salt, WebId, "1797189791"),
            TikTokSignature.Compute(Salt, WebId, "1797189792"));
    }

    [Fact]
    public void The_salt_is_read_out_of_the_real_bundle()
    {
        Assert.Equal(Salt, TikTokSaltExtractor.Extract(TikTokFixtures.Bundle()));
    }

    [Fact]
    public void An_ambiguous_or_empty_bundle_yields_no_salt()
    {
        Assert.Null(TikTokSaltExtractor.Extract(string.Empty));
        Assert.Null(TikTokSaltExtractor.Extract("\"short\""));
        Assert.Null(TikTokSaltExtractor.Extract("\"A1B&2C#3D$4E@5F!\" and \"G6H&7I#8J$9K@0L!\""));
    }

    [Fact]
    public void The_page_scripts_are_read_in_order_with_the_app_chunk_first()
    {
        var page = SaltPageWith(
            "https://sf16-website.example.test/chunks/7504.5eecda6300f7be2e.js",
            "https://sf16-website.example.test/chunks/_app-ab175f224be1f65a.js");

        var scripts = TikTokBundleLinks.ExtractScriptUrls(page, TikTokEndpoints.SaltPageUrl());
        var chunks = TikTokBundleLinks.CandidateChunks(scripts, TikTokEndpoints.MaxBundleChunks);

        Assert.Equal(2, scripts.Count);
        Assert.EndsWith("_app-ab175f224be1f65a.js", chunks[0].AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public void Parser_is_pure()
    {
        foreach (var type in new[] { typeof(TikTokTopAdsParser), typeof(TikTokSaltExtractor), typeof(TikTokBundleLinks) })
        {
            Assert.Empty(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                Assert.All(method.GetParameters(), parameter => Assert.True(
                    parameter.ParameterType == typeof(string)
                    || parameter.ParameterType == typeof(int)
                    || parameter.ParameterType == typeof(Uri)
                    || parameter.ParameterType == typeof(IReadOnlyList<Uri>),
                    $"{type.Name}.{method.Name} takes {parameter.ParameterType.Name}"));
            }
        }
    }

    private static (TikTokAdapter Adapter, RecordedUpstreamFetcher Fetcher) AdapterOver(params TikTokFixture[] fixtures)
    {
        var fetcher = new RecordedUpstreamFetcher();

        foreach (var fixture in fixtures)
        {
            fetcher.Enqueue(TikTokEndpoints.TopAdsListPath, fixture.ResponseBody);
        }

        return (new TikTokAdapter(fetcher, SignatureFor(fetcher), new TikTokMediaIndex(TimeProvider.System)), fetcher);
    }

    /// <summary>An adapter over bodies the test writes itself, for the answers no capture holds.</summary>
    private static (TikTokAdapter Adapter, RecordedUpstreamFetcher Fetcher) AdapterOver(params string[] bodies)
    {
        var fetcher = new RecordedUpstreamFetcher();

        foreach (var body in bodies)
        {
            fetcher.Enqueue(TikTokEndpoints.TopAdsListPath, body);
        }

        return (new TikTokAdapter(fetcher, SignatureFor(fetcher), new TikTokMediaIndex(TimeProvider.System)), fetcher);
    }

    private static (TikTokAdapter Adapter, RecordedUpstreamFetcher Fetcher) AdapterOver(
        TikTokOptions options,
        params TikTokFixture[] fixtures)
    {
        var fetcher = new RecordedUpstreamFetcher();

        foreach (var fixture in fixtures)
        {
            fetcher.Enqueue(TikTokEndpoints.TopAdsListPath, fixture.ResponseBody);
        }

        return (new TikTokAdapter(fetcher, Signature(fetcher, options), new TikTokMediaIndex(TimeProvider.System)), fetcher);
    }

    private static TikTokSignatureProvider SignatureFor(IUpstreamFetcher fetcher) => Signature(fetcher, new TikTokOptions
    {
        Salt = Salt,
        WebId = WebId,
        ExtractSaltFromBundle = true,
    });

    private static TikTokSignatureProvider Signature(IUpstreamFetcher fetcher, TikTokOptions options) =>
        new(new TikTokSaltProvider(fetcher, options, TimeProvider.System), options, TimeProvider.System);

    /// <summary>The same request, whatever order the query keys happen to be written in.</summary>
    private static void AssertSameParameters(Uri captured, Uri built)
    {
        Assert.Equal(captured.GetLeftPart(UriPartial.Path), built.GetLeftPart(UriPartial.Path));

        var expected = captured.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Order(StringComparer.Ordinal)
            .ToArray();

        var actual = built.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(expected, actual);
    }

    private static string Parameter(Uri url, string name)
    {
        foreach (var pair in url.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=', StringComparison.Ordinal);

            if (separator > 0 && string.Equals(pair[..separator], name, StringComparison.Ordinal))
            {
                return pair[(separator + 1)..];
            }
        }

        return string.Empty;
    }

    /// <summary>A configured salt with bundle extraction off, so a refusal cannot be repaired.</summary>
    private static TikTokOptions SaltConfiguredOnly() => new()
    {
        Salt = Salt,
        WebId = WebId,
        ExtractSaltFromBundle = false,
    };

    private static string SaltPageWith(params string[] scripts) =>
        "<!DOCTYPE html><html><head>"
        + string.Join(string.Empty, scripts.Select(script => $"<script src=\"{script}\"></script>"))
        + "</head><body>top ads</body></html>";

    private static string SaltBundleWith(string salt) =>
        $"(self.webpackChunk_N_E=self.webpackChunk_N_E||[]).push([[1],{{}}]);var eP=\"{salt}\",eC=!1;";

    private static AdQuery Query(
        CountryCode country = CountryCode.SaudiArabia,
        bool videoOnly = false) =>
        new(
            Keyword.Create("coffee"),
            country,
            new DateRange(new DateOnly(2026, 11, 13), new DateOnly(2026, 12, 13)),
            ResultsPerSource: 150,
            videoOnly);

    private static async Task<IReadOnlyList<AdCard>> CardsAsync(TikTokAdapter adapter) =>
        (await PagesAsync(adapter)).SelectMany(page => page.Cards).ToArray();

    private static async Task<List<AdPage>> PagesAsync(TikTokAdapter adapter, int resultsPerSource = 150)
    {
        var pages = new List<AdPage>();
        var query = Query() with { ResultsPerSource = resultsPerSource };

        await foreach (var page in adapter.SearchAsync(query, TestContext.Current.CancellationToken))
        {
            pages.Add(page);
        }

        return pages;
    }

    /// <summary>Keeps the first records of a captured page and adds records that cannot parse.</summary>
    private static string Truncate(string body, int keep)
    {
        var root = JsonNode.Parse(body)!.AsObject();
        var materials = root[TikTokTopAdsParser.DataField]![TikTokTopAdsParser.MaterialsField]!.AsArray();
        var kept = new JsonArray();

        for (var index = 0; index < materials.Count && index < keep; index++)
        {
            kept.Add(materials[index]!.DeepClone());
        }

        for (var index = 0; index < 20; index++)
        {
            kept.Add(new JsonObject { ["nothing"] = JsonValue.Create(1) });
        }

        root[TikTokTopAdsParser.DataField]![TikTokTopAdsParser.MaterialsField] = kept;

        return root.ToJsonString();
    }
}
