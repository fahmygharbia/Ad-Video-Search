using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;
using AdVideoSearch.Infrastructure.Sources.Google;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// The one test that touches the real platform. It needs network access and is opt-in: set
/// ADVIDEOSEARCH_LIVE_SMOKE=1 to run it. Everything else in this suite runs against recorded
/// responses.
/// </summary>
[Trait("Category", "Smoke")]
public sealed class GoogleLiveSmokeTests
{
    private const string EnableVariable = "ADVIDEOSEARCH_LIVE_SMOKE";

    [Fact]
    public async Task One_real_search_returns_cards_and_no_fault()
    {
        Assert.SkipWhen(
            Environment.GetEnvironmentVariable(EnableVariable) != "1",
            $"Live smoke test: it needs network access to adstransparency.google.com. Set {EnableVariable}=1 to run it.");

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var adapter = new GoogleAdapter(new LiveFetcher(http));

        var pages = new List<AdPage>();

        await foreach (var page in adapter.SearchAsync(
            new AdQuery(
                Keyword.Create("nike"),
                CountryCode.Egypt,
                new DateRange(new DateOnly(2026, 9, 14), new DateOnly(2026, 12, 13)),
                ResultsPerSource: 80,
                VideoOnly: false),
            TestContext.Current.CancellationToken))
        {
            pages.Add(page);
        }

        var cards = pages.SelectMany(page => page.Cards).ToArray();

        // A blocked or changed platform must fail loudly here: this is the early warning that a
        // page moved (design 11.2).
        Assert.NotEmpty(cards);
        Assert.All(cards, card => Assert.False(string.IsNullOrEmpty(card.AdId)));
        Assert.All(cards, card => Assert.NotNull(card.FirstShown));
        Assert.All(cards, card => Assert.StartsWith("https://", card.SourceUrl.ToString(), StringComparison.Ordinal));
        Assert.True(pages[0].TotalAvailable > 0, "the platform's own count must come back");
    }

    /// <summary>The real network, for the smoke test only.</summary>
    private sealed class LiveFetcher : IUpstreamFetcher
    {
        private readonly HttpClient _http;

        public LiveFetcher(HttpClient http) => _http = http;

        public async Task<UpstreamResponse> SendAsync(UpstreamRequest request, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(request);

            using var message = new HttpRequestMessage(request.Method, request.Url)
            {
                Content = new StringContent(request.FormBody ?? string.Empty),
            };

            message.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(request.ContentType ?? "text/plain");

            foreach (var header in request.Headers)
            {
                message.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            using var response = await _http.SendAsync(message, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            return new UpstreamResponse((int)response.StatusCode, body, response.Content.Headers.ContentType?.ToString());
        }
    }
}
