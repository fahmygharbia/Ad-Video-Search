using AdVideoSearch.Application.Search;
using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Tests.Unit;

/// <summary>
/// The pipeline's own rules: validation, the cache key, ordering, quota and the partial-result
/// behaviour that makes one failing source degrade one chip instead of the grid.
/// </summary>
public sealed class SearchPipelineTests
{
    private static readonly DateOnly Today = new(2026, 12, 13);

    [Fact]
    public void A_valid_request_gets_the_design_defaults()
    {
        var result = SearchRequestValidator.Validate(new SearchInput("nike", "Egypt", null, null, null, null, null), Today);

        Assert.True(result.IsValid);
        var request = result.Request!;
        Assert.Equal(150, request.ResultsPerSource);
        Assert.True(request.VideoOnly);
        Assert.Equal(new DateRange(Today.AddDays(-90), Today), request.DateRange);
        Assert.Equal(3, request.Sources.Count);
    }

    [Theory]
    [InlineData("n")]
    [InlineData("nike OR adidas")]
    [InlineData("nike -adidas")]
    [InlineData("")]
    public void A_rejected_keyword_names_its_field(string keyword)
    {
        var result = SearchRequestValidator.Validate(new SearchInput(keyword, "Egypt", null, null, null, null, null), Today);

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, failure => failure.Field == "keyword");
    }

    [Fact]
    public void An_unknown_country_is_refused_rather_than_coerced()
    {
        var result = SearchRequestValidator.Validate(new SearchInput("nike", "Atlantis", null, null, null, null, null), Today);

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, failure => failure.Field == "country");
    }

    [Fact]
    public void A_future_end_date_is_refused()
    {
        var result = SearchRequestValidator.Validate(
            new SearchInput("nike", "Egypt", null, Today.AddDays(1), null, null, null),
            Today);

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, failure => failure.Field == "to");
    }

    [Fact]
    public void An_inverted_range_is_refused()
    {
        var result = SearchRequestValidator.Validate(
            new SearchInput("nike", "Egypt", Today, Today.AddDays(-5), null, null, null),
            Today);

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, failure => failure.Field == "from");
    }

    [Theory]
    [InlineData(49)]
    [InlineData(501)]
    public void Results_per_source_stays_inside_its_window(int results)
    {
        var result = SearchRequestValidator.Validate(
            new SearchInput("nike", "Egypt", null, null, results, null, null),
            Today);

        Assert.False(result.IsValid);
        Assert.Contains(result.Failures, failure => failure.Field == "resultsPerSource");
    }

    [Fact]
    public void The_cache_key_ignores_presentation_and_folds_the_keyword()
    {
        var first = Request("Nike  Running");
        var second = Request("running nike");

        Assert.Equal(SearchCacheKey.For(first), SearchCacheKey.For(second));
    }

    [Fact]
    public void The_cache_key_changes_with_the_query_and_not_with_the_page()
    {
        var egypt = Request("nike");
        var saudi = Request("nike", CountryCode.SaudiArabia);
        var videoOff = Request("nike", videoOnly: false);

        Assert.NotEqual(SearchCacheKey.For(egypt), SearchCacheKey.For(saudi));
        Assert.NotEqual(SearchCacheKey.For(egypt), SearchCacheKey.For(videoOff));
    }

    [Fact]
    public void Duplicate_cards_collapse_on_source_and_ad_id()
    {
        var cards = new[]
        {
            Card("google:CR1", new DateOnly(2026, 1, 1)),
            Card("google:CR1", new DateOnly(2026, 1, 1)),
            Card("google:CR2", new DateOnly(2026, 2, 1)),
        };

        var merged = MergeService.Merge(cards);

        Assert.Equal(2, merged.Count);
    }

    [Fact]
    public void The_longest_running_card_is_first_and_dated_cards_come_before_undated_ones()
    {
        var cards = new[]
        {
            Card("google:CR3", firstShown: null),
            Card("google:CR2", new DateOnly(2026, 6, 1)),
            Card("google:CR1", new DateOnly(2025, 1, 1)),
        };

        var merged = MergeService.Merge(cards);

        Assert.Equal(["google:CR1", "google:CR2", "google:CR3"], merged.Select(card => card.InternalKey));
    }

    [Fact]
    public void Ordering_is_deterministic_for_equal_dates()
    {
        var cards = new[]
        {
            Card("google:CRB", new DateOnly(2026, 1, 1)),
            Card("google:CRA", new DateOnly(2026, 1, 1)),
        };

        var first = MergeService.Merge(cards);
        var second = MergeService.Merge(cards.Reverse().ToArray());

        Assert.Equal(first.Select(card => card.InternalKey), second.Select(card => card.InternalKey));
        Assert.Equal("google:CRA", first[0].InternalKey);
    }

    [Fact]
    public void A_card_outside_the_window_is_dropped_when_the_source_cannot_push_dates()
    {
        var cards = new[]
        {
            Card("google:OLD", new DateOnly(2024, 1, 1), lastShown: new DateOnly(2024, 2, 1)),
            Card("google:NEW", new DateOnly(2026, 11, 1), lastShown: new DateOnly(2026, 12, 1)),
        };

        var within = MergeService.WithinWindow(cards, new DateRange(Today.AddDays(-90), Today));

        Assert.Single(within);
        Assert.Equal("google:NEW", within[0].InternalKey);
    }

    [Fact]
    public async Task One_failing_source_does_not_cancel_another()
    {
        var throttled = StubAdapter.Faulting(
            SourceId.Google,
            SourceSurface.TransparencyCenter,
            AdapterFault.Throttled,
            "Google asked us to slow down.");

        var healthy = StubAdapter.Of(
            SourceId.TikTok,
            SourceSurface.CreativeCenter,
            Page(SourceId.TikTok, SourceSurface.CreativeCenter, Card("tiktok:1", new DateOnly(2026, 11, 1))));

        var outcome = await Orchestrator(throttled, healthy)
            .SearchAsync(Request("nike"), TestContext.Current.CancellationToken);

        Assert.Equal(SourceState.Throttled, outcome.Sources[SourceId.Google].State);
        Assert.Equal(AdapterFault.Throttled, outcome.Sources[SourceId.Google].Fault);
        Assert.Equal(SourceState.Ok, outcome.Sources[SourceId.TikTok].State);
        Assert.Single(outcome.Cards);
        Assert.Equal("Google asked us to slow down.", outcome.Sources[SourceId.Google].Reason);
    }

    [Fact]
    public async Task A_slow_source_is_partial_and_keeps_what_arrived()
    {
        var slow = StubAdapter.Slow(
            SourceId.Google,
            SourceSurface.TransparencyCenter,
            Page(SourceId.Google, SourceSurface.TransparencyCenter, Card("google:1", new DateOnly(2026, 11, 1))),
            TimeSpan.FromSeconds(30),
            Page(SourceId.Google, SourceSurface.TransparencyCenter, Card("google:2", new DateOnly(2026, 12, 1))));

        var outcome = await Orchestrator(TimeSpan.FromMilliseconds(150), slow)
            .SearchAsync(Request("nike"), TestContext.Current.CancellationToken);

        Assert.Equal(SourceState.Partial, outcome.Sources[SourceId.Google].State);
        Assert.Equal(AdapterFault.Timeout, outcome.Sources[SourceId.Google].Fault);
        Assert.Single(outcome.Cards);
    }

    [Fact]
    public async Task A_source_that_cannot_serve_the_country_is_dropped_with_its_reason()
    {
        var limited = StubAdapter.Of(
            SourceId.TikTok,
            SourceSurface.CreativeCenter,
            Page(SourceId.TikTok, SourceSurface.CreativeCenter),
            [CountryCode.SaudiArabia, CountryCode.UnitedArabEmirates]);

        var outcome = await Orchestrator(limited)
            .SearchAsync(Request("nike", sources: [SourceId.TikTok]), TestContext.Current.CancellationToken);

        Assert.Equal(SourceState.NotSupported, outcome.Sources[SourceId.TikTok].State);
        Assert.Contains("does not cover", outcome.Sources[SourceId.TikTok].Reason, StringComparison.Ordinal);
        Assert.Empty(outcome.Cards);
    }

    private static SearchOrchestrator Orchestrator(params IAdSourceAdapter[] adapters) =>
        Orchestrator(TimeSpan.FromSeconds(20), adapters);

    private static SearchOrchestrator Orchestrator(TimeSpan timeout, params IAdSourceAdapter[] adapters)
    {
        var registry = new SourceRegistry(adapters);
        var cache = new CacheCoordinator(new NullCache(), TimeProvider.System, TimeSpan.FromMinutes(10));

        return new SearchOrchestrator(registry, cache, TimeProvider.System, timeout);
    }

    private static SearchRequest Request(
        string keyword,
        CountryCode country = CountryCode.Egypt,
        bool videoOnly = true,
        IReadOnlyList<SourceId>? sources = null) =>
        new(
            Keyword.Create(keyword),
            country,
            new DateRange(Today.AddDays(-90), Today),
            150,
            videoOnly,
            sources ?? [SourceId.Google, SourceId.TikTok]);

    private static AdCard Card(string internalKey, DateOnly? firstShown, DateOnly? lastShown = null) => new(
        internalKey.StartsWith("google:", StringComparison.Ordinal) ? SourceId.Google : SourceId.TikTok,
        internalKey.StartsWith("google:", StringComparison.Ordinal) ? SourceSurface.TransparencyCenter : SourceSurface.CreativeCenter,
        internalKey,
        "Advertiser",
        AdvertiserVerified: true,
        Title: null,
        BodyText: null,
        ThumbnailUrl: null,
        MediaType.Video,
        firstShown,
        lastShown ?? firstShown,
        IsActive: null,
        Duration: null,
        LanguageCode: null,
        LanguageConfidence.Unknown,
        Countries: null,
        Engagement: null,
        CtaLabel: null,
        DestinationDomain: "example.com",
        new Uri("https://adstransparency.google.com/advertiser/AR1/creative/CR1?region=EG"),
        internalKey);

    private static AdPage Page(SourceId source, SourceSurface surface, params AdCard[] cards) =>
        new(source, surface, 0, cards, cards.Length, HasMore: false);

    private sealed class NullCache : ISearchCache
    {
        public bool TryGet(string key, out SearchOutcome? outcome)
        {
            outcome = null;

            return false;
        }

        public void Set(string key, SearchOutcome outcome, TimeSpan ttl)
        {
        }
    }

    private sealed class StubAdapter : IAdSourceAdapter
    {
        private readonly Func<CancellationToken, IAsyncEnumerable<AdPage>> _run;

        private StubAdapter(
            SourceId source,
            SourceSurface surface,
            Func<CancellationToken, IAsyncEnumerable<AdPage>> run,
            IReadOnlyList<CountryCode>? countries)
        {
            _run = run;
            Source = source;
            Surface = surface;
            Capabilities = new SourceCapabilities(
                source,
                surface,
                source.ToString(),
                supportsKeyword: true,
                supportsCountry: true,
                supportsDateRangePush: false,
                supportsPaging: true,
                40,
                new Dictionary<AdField, FieldAvailability>(),
                MediaAvailability.PreviewOnly,
                new SourceRateProfile(1, 1, 1_000),
                countries);
        }

        public SourceId Source { get; }

        public SourceSurface Surface { get; }

        public SourceCapabilities Capabilities { get; }

        public static StubAdapter Of(
            SourceId source,
            SourceSurface surface,
            params AdPage[] pages) => Of(source, surface, pages, countries: null);

        public static StubAdapter Of(
            SourceId source,
            SourceSurface surface,
            AdPage page,
            IReadOnlyList<CountryCode> countries) => Of(source, surface, [page], countries);

        public static StubAdapter Faulting(
            SourceId source,
            SourceSurface surface,
            AdapterFault fault,
            string message) => new(source, surface, _ => new FaultEnumerable(fault, message), countries: null);

        public static StubAdapter Slow(
            SourceId source,
            SourceSurface surface,
            AdPage first,
            TimeSpan delay,
            AdPage second) => new(source, surface, ct => SlowAsync(first, delay, second, ct), countries: null);

        public IAsyncEnumerable<AdPage> SearchAsync(AdQuery query, CancellationToken ct) => _run(ct);

        public Task<AdDetail> GetDetailAsync(AdRef adRef, CancellationToken ct) =>
            throw new AdapterFaultException(AdapterFault.NotSupported, "not in this test");

        public Task<MediaDescriptor> ResolveMediaAsync(AdRef adRef, CancellationToken ct) =>
            throw new AdapterFaultException(AdapterFault.NotSupported, "not in this test");

        private static StubAdapter Of(
            SourceId source,
            SourceSurface surface,
            AdPage[] pages,
            IReadOnlyList<CountryCode>? countries) =>
            new(source, surface, _ => AsAsync(pages), countries);

        private static async IAsyncEnumerable<AdPage> AsAsync(AdPage[] pages)
        {
            foreach (var page in pages)
            {
                await Task.Yield();
                yield return page;
            }
        }

        private static async IAsyncEnumerable<AdPage> SlowAsync(
            AdPage first,
            TimeSpan delay,
            AdPage second,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            yield return first;

            await Task.Delay(delay, ct).ConfigureAwait(false);

            yield return second;
        }

        /// <summary>A source that fails before its first page, the way a throttled adapter does.</summary>
        private sealed class FaultEnumerable : IAsyncEnumerable<AdPage>, IAsyncEnumerator<AdPage>
        {
            private readonly AdapterFaultException _error;

            public FaultEnumerable(AdapterFault fault, string message) =>
                _error = new AdapterFaultException(fault, message);

            public AdPage Current => throw _error;

            public IAsyncEnumerator<AdPage> GetAsyncEnumerator(CancellationToken cancellationToken = default) => this;

            public ValueTask<bool> MoveNextAsync() => throw _error;

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
