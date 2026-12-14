using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain.Sources;
using System.Net.Http.Headers;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;
using AdVideoSearch.Application.Ports;
using AdVideoSearch.Infrastructure.Sources.TikTok;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// The one TikTok test that touches the real platform, and the relay proof the milestone asks
/// for: a real keyword search, a real 720p mp4 downloaded to disk and deleted. Opt-in, because it
/// needs the network and one request a second: set ADVIDEOSEARCH_LIVE_TIKTOK=1 to run it.
/// </summary>
[Trait("Category", "Smoke")]
public sealed class TikTokLiveSmokeTests
{
    private const string EnableVariable = "ADVIDEOSEARCH_LIVE_TIKTOK";
    private const string Salt = "A7B&9z#1G6$2K@8M!3";

    [Fact]
    public async Task One_real_search_returns_cards_and_a_real_mp4_downloads_and_is_deleted()
    {
        Assert.SkipWhen(
            Environment.GetEnvironmentVariable(EnableVariable) != "1",
            $"Live smoke test: it needs network access to ads.tiktok.com and its CDN. Set {EnableVariable}=1 to run it.");

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        var options = new TikTokOptions { Salt = Salt, WebId = "advideosearch-live-smoke", ExtractSaltFromBundle = false };
        var adapter = new TikTokAdapter(
            new LiveFetcher(http),
            new TikTokSignatureProvider(new TikTokSaltProvider(new LiveFetcher(http), options, TimeProvider.System), options, TimeProvider.System),
            new TikTokMediaIndex(TimeProvider.System));

        var cards = new List<AdCard>();
        var total = default(int?);

        await foreach (var page in adapter.SearchAsync(
            new AdQuery(
                Keyword.Create("coffee"),
                CountryCode.SaudiArabia,
                new DateRange(new DateOnly(2026, 11, 13), new DateOnly(2026, 12, 13)),
                ResultsPerSource: 40,
                VideoOnly: true),
            TestContext.Current.CancellationToken))
        {
            cards.AddRange(page.Cards);
            total ??= page.TotalAvailable;
        }

        // A changed page, a refused signature or a block must fail loudly here: this is the early
        // warning that the platform moved (design 11.2).
        Assert.NotEmpty(cards);
        Assert.True(total > 0, "the platform's own count must come back");
        Assert.All(cards, card => Assert.Null(card.AdId));
        Assert.All(cards, card => Assert.Equal(MediaType.Video, card.MediaType));
        Assert.All(cards, card => Assert.StartsWith("https://", card.SourceUrl.ToString(), StringComparison.Ordinal));

        // The relay, on the platform's own bytes: resolve at job start, write to disk, delete.
        var descriptor = await adapter.ResolveMediaAsync(
            new AdRef(SourceId.TikTok, SourceSurface.CreativeCenter, cards[0].InternalKey),
            TestContext.Current.CancellationToken);

        Assert.Equal("video/mp4", descriptor.ContentType);

        var root = Path.Combine(Path.GetTempPath(), "advideosearch-tiktok-live", Guid.NewGuid().ToString("N"));
        var files = new TempFileStore(root);
        files.EnsureRoot();

        try
        {
            var jobs = new DownloadJobStore(TimeProvider.System);
            var audit = new DeletionAudit();
            var settlement = new JobSettlement(jobs, files, audit, TimeProvider.System);

            var job = jobs.Create(
                "live-smoke",
                descriptor.Url,
                descriptor.ContentType,
                descriptor.SupportsRange,
                DateTimeOffset.UtcNow,
                TimeSpan.FromMinutes(60),
                (id, token) => files.CreatePath(id, token));

            var relay = new MediaRelay(files, jobs, settlement, http, TimeProvider.System);

            await relay.RunAsync(job, TestContext.Current.CancellationToken);

            var finished = jobs.Find(job.Id);

            Assert.NotNull(finished);
            Assert.Equal(JobState.Done, finished.State);
            Assert.True(finished.BytesWritten > 100_000, $"the downloaded mp4 is {finished.BytesWritten} bytes");

            // The bytes were a real mp4 container before the file went away.
            Assert.Equal(MediaFixtures.Mp4Header, MediaFixtures.ReadHead(descriptor.Url, http, TestContext.Current.CancellationToken));

            Assert.False(files.Exists(job.TempPath));
            Assert.Empty(files.Enumerate());
            Assert.Contains(audit.Records, record => record.JobId == job.Id && record.Bytes == finished.BytesWritten);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    /// <summary>The real network, for the smoke test only.</summary>
    private sealed class LiveFetcher : IUpstreamFetcher
    {
        private readonly HttpClient _http;

        public LiveFetcher(HttpClient http) => _http = http;

        public async Task<UpstreamResponse> SendAsync(UpstreamRequest request, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(request);

            using var message = new HttpRequestMessage(request.Method, request.Url);

            foreach (var header in request.Headers)
            {
                message.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            using var response = await _http.SendAsync(message, ct).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

            return new UpstreamResponse((int)response.StatusCode, body, response.Content.Headers.ContentType?.ToString());
        }
    }

    /// <summary>Reads the first twelve bytes of the same media the relay just wrote, for the mp4 check.</summary>
    private static class MediaFixtures
    {
        public const string Mp4Header = "ftyp";

        public static string ReadHead(Uri url, HttpClient http, CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(0, 11);

            using var response = http.Send(request, ct);
            using var stream = response.Content.ReadAsStream(ct);
            var head = new byte[12];
            stream.ReadExactly(head);

            return System.Text.Encoding.ASCII.GetString(head, 4, 4);
        }
    }
}
