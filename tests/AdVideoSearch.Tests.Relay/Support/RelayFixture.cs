using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;

namespace AdVideoSearch.Tests.Relay.Support;

/// <summary>
/// One relay, its temp root and its clock, built the way the API builds them so a deletion test
/// exercises the shipped components rather than a stand-in.
/// </summary>
internal sealed class RelayFixture : IDisposable
{
    public RelayFixture(byte[]? media = null, MediaHostOptions? host = null)
    {
        Root = Path.Combine(Path.GetTempPath(), "advideosearch-relay-tests", Guid.NewGuid().ToString("N"));

        Options = new RelayOptions
        {
            TempRoot = Root,
            MaxAgeMinutes = 60,
            AbandonSeconds = 60,
            PerUserMaxBytes = 2_147_483_648,
            GlobalMaxBytes = 10_737_418_240,
            MaxBatchItems = 20,
        };

        Files = new TempFileStore(Root);
        Files.EnsureRoot();
        Clock = new ManualClock();
        Jobs = new DownloadJobStore(Clock);
        Audit = new DeletionAudit();
        Settlement = new JobSettlement(Jobs, Files, Audit, Clock);

        Host = new MediaHost(media ?? MediaBytes)
        {
            HonourRange = host?.HonourRange ?? true,
            ChunkDelay = host?.ChunkDelay ?? TimeSpan.Zero,
            ChunkSize = host?.ChunkSize ?? 4096,
            Status = host?.Status ?? System.Net.HttpStatusCode.OK,
        };

        Http = new HttpClient(Host);
        Relay = new MediaRelay(Files, Jobs, Settlement, Http, Clock);
        Budget = new DiskBudget(Jobs, Options);
        Sweeper = new TempFileSweeper(Files, Jobs, Settlement, Clock, Options);
        Zips = new ZipStreamer(Files, Settlement);
        Batches = new BatchDownloadService(Clock, Options);
        Runner = new BatchRunner(Resolver, Relay, Jobs, Budget, Settlement, Files, Zips, Clock, Options);
    }

    /// <summary>Eight kilobytes of media, enough to arrive in several chunks.</summary>
    public static byte[] MediaBytes { get; } = Enumerable.Range(0, 8192).Select(value => (byte)(value % 251)).ToArray();

    public string Root { get; }

    public RelayOptions Options { get; }

    public TempFileStore Files { get; }

    public DownloadJobStore Jobs { get; }

    public DeletionAudit Audit { get; }

    public JobSettlement Settlement { get; }

    public ManualClock Clock { get; }

    public MediaHost Host { get; }

    public HttpClient Http { get; }

    public MediaRelay Relay { get; }

    public DiskBudget Budget { get; }

    public TempFileSweeper Sweeper { get; }

    public ZipStreamer Zips { get; }

    public BatchDownloadService Batches { get; }

    public FakeMediaResolver Resolver { get; } = new();

    public BatchRunner Runner { get; }

    public DownloadJob Start(string user = "user-1", bool supportsRange = true) =>
        Jobs.Create(
            user,
            new Uri("https://cdn.example.com/media/creative.mp4"),
            "video/mp4",
            supportsRange,
            Clock.GetUtcNow(),
            TimeSpan.FromMinutes(Options.MaxAgeMinutes),
            (id, token) => Files.CreatePath(id, token));

    /// <summary>Every partial file under the temp root, which is what "empty directory" means.</summary>
    public string[] FilesOnDisk() => Files.Enumerate().ToArray();

    public async Task WaitForFileAsync(DownloadJob job)
    {
        for (var attempt = 0; attempt < 500; attempt++)
        {
            if (Files.Exists(job.TempPath) && Files.Length(job.TempPath) > 0)
            {
                return;
            }

            await Task.Delay(10).ConfigureAwait(false);
        }

        throw new TimeoutException($"The temporary file for job {job.Id} never appeared.");
    }

    /// <summary>Waits until the condition holds, so a batch test never races its own queue.</summary>
    public static async Task WaitUntilAsync(Func<bool> condition, string because)
    {
        for (var attempt = 0; attempt < 1000; attempt++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10).ConfigureAwait(false);
        }

        throw new TimeoutException(because);
    }

    public void Dispose()
    {
        Http.Dispose();

        try
        {
            if (Directory.Exists(Root))
            {
                Directory.Delete(Root, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover directory in the temp folder is not a test failure.
        }
    }
}

/// <summary>The media host's knobs, named at the call site.</summary>
internal sealed record MediaHostOptions(
    bool HonourRange = true,
    TimeSpan? ChunkDelay = null,
    int ChunkSize = 4096,
    System.Net.HttpStatusCode? Status = null);
