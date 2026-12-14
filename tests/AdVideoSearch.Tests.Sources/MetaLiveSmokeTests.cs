using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Infrastructure.Browser;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;
using AdVideoSearch.Application.Ports;
using AdVideoSearch.Infrastructure.Sources.Meta;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// The one test that touches the real platform (design 11.2: MetaSmokeTests, excluded from
/// pull-request CI and run deliberately). It is opt-in: set ADVIDEOSEARCH_LIVE_META=1 to run it. It
/// performs one real search and downloads one real mp4, in one browser process, which is the whole
/// measured path end to end: challenge, document, relay JSON, card, media link, bytes on disk, and
/// the file gone again.
/// </summary>
[Trait("Category", "Smoke")]
public sealed class MetaLiveSmokeTests
{
    private const string EnableVariable = "ADVIDEOSEARCH_LIVE_META";

    [Fact]
    public async Task One_real_search_and_one_real_video_download_end_to_end()
    {
        Assert.SkipWhen(
            Environment.GetEnvironmentVariable(EnableVariable) != "1",
            $"Live smoke test: it needs network access to the Meta Ad Library and the Meta CDN, plus a headless Chrome. Set {EnableVariable}=1 to run it.");

        var options = new BrowserOptions { PoolSize = 1, SessionMaxSearches = 20, NavigationTimeoutSeconds = 20 };

        await using var pool = new BrowserPool(new PlaywrightBrowserProcessFactory(options), options, TimeProvider.System);
        var adapter = new MetaAdapter(pool, new MetaMediaIndex(TimeProvider.System));

        var pages = new List<AdPage>();

        await foreach (var page in adapter.SearchAsync(Query(), TestContext.Current.CancellationToken))
        {
            pages.Add(page);
        }

        var only = Assert.Single(pages);
        var cards = only.Cards;

        // A blocked or changed platform fails loudly here: this is the early warning that the page
        // moved (design 11.2).
        Assert.NotEmpty(cards);
        Assert.InRange(cards.Count, 1, MetaEndpoints.MaxRecordsPerFetch);
        Assert.All(cards, card => Assert.False(string.IsNullOrEmpty(card.AdId)));
        Assert.All(cards, card => Assert.NotNull(card.FirstShown));
        Assert.All(cards, card => Assert.StartsWith("https://www.facebook.com/ads/library/", card.SourceUrl.ToString(), StringComparison.Ordinal));
        Assert.False(only.HasMore);
        Assert.True(only.TotalAvailable > cards.Count, $"the platform's own count is {only.TotalAvailable}");

        var video = cards.First(card => card.MediaType == MediaType.Video);
        var descriptor = await adapter.ResolveMediaAsync(
            new AdRef(SourceId.Meta, SourceSurface.AdLibrary, video.InternalKey),
            TestContext.Current.CancellationToken);

        Assert.Equal("video/mp4", descriptor.ContentType);

        var root = Path.Combine(Path.GetTempPath(), "advideosearch-meta-live", Guid.NewGuid().ToString("N"));
        var files = new TempFileStore(root);
        files.EnsureRoot();

        try
        {
            var jobs = new DownloadJobStore(TimeProvider.System);
            var audit = new DeletionAudit();
            var settlement = new JobSettlement(jobs, files, audit, TimeProvider.System);
            var relay = new MediaRelay(files, jobs, settlement, new HttpClient(), TimeProvider.System);

            var job = jobs.Create(
                "live-smoke",
                descriptor.Url,
                descriptor.ContentType,
                descriptor.SupportsRange,
                DateTimeOffset.UtcNow,
                TimeSpan.FromMinutes(60),
                (id, token) => files.CreatePath(id, token));

            var run = relay.RunAsync(job, TestContext.Current.CancellationToken);

            await WaitForFileAsync(files, job);
            var head = ReadHead(job.TempPath);

            Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(head, 4, 4));

            await run;

            var finished = jobs.Find(job.Id);

            Assert.NotNull(finished);
            Assert.Equal(JobState.Done, finished.State);
            Assert.True(finished.BytesWritten > 100_000, $"the mp4 was {finished.BytesWritten} bytes");

            // The promise the relay makes: nothing survives, and the deletion is audited.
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

    private static async Task WaitForFileAsync(TempFileStore files, DownloadJob job)
    {
        for (var attempt = 0; attempt < 600; attempt++)
        {
            if (files.Exists(job.TempPath) && files.Length(job.TempPath) > 0)
            {
                return;
            }

            await Task.Delay(10).ConfigureAwait(false);
        }

        throw new TimeoutException("The temporary file never appeared.");
    }

    private static byte[] ReadHead(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var head = new byte[12];
        stream.ReadExactly(head);

        return head;
    }

    private static AdQuery Query() =>
        new(
            Keyword.Create("nike"),
            CountryCode.Egypt,
            new DateRange(new DateOnly(2026, 9, 14), new DateOnly(2026, 12, 13)),
            ResultsPerSource: 150,
            VideoOnly: true);
}
