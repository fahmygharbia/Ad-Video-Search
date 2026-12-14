using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain.Sources;
using System.Net;
using System.Net.Http.Headers;
using AdVideoSearch.Infrastructure.Browser;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;
using AdVideoSearch.Application.Ports;
using AdVideoSearch.Infrastructure.Sources.Meta;
using AdVideoSearch.Tests.Support;
using AdVideoSearch.Tests.Sources.Support;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// The relay proven on Meta's own media: a video card becomes a media descriptor, the descriptor
/// becomes bytes on disk, and the file is gone before the job is reported done (design 8.4,
/// criterion 1). The bytes are the mp4 recorded from the platform on 13 December 2026.
/// </summary>
public sealed class MetaMediaRelayTests
{
    [Fact]
    public async Task A_meta_video_downloads_to_disk_as_an_mp4_and_is_deleted()
    {
        var root = Path.Combine(Path.GetTempPath(), "advideosearch-meta-relay", Guid.NewGuid().ToString("N"));
        var files = new TempFileStore(root);
        files.EnsureRoot();

        try
        {
            var jobs = new DownloadJobStore(TimeProvider.System);
            var audit = new DeletionAudit();
            var settlement = new JobSettlement(jobs, files, audit, TimeProvider.System);
            var media = new RecordedMediaHost(MetaFixtures.Media);

            var descriptor = await DescriptorAsync();
            var job = jobs.Create(
                "user-1",
                new Uri(media.BaseAddress, "media/1683875283373637.mp4"),
                descriptor.ContentType,
                descriptor.SupportsRange,
                DateTimeOffset.UtcNow,
                TimeSpan.FromMinutes(60),
                (id, token) => files.CreatePath(id, token));

            var relay = new MediaRelay(files, jobs, settlement, new HttpClient(media), TimeProvider.System);
            var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            relay.Completed += (_, _) => completed.TrySetResult(true);

            var run = relay.RunAsync(job, TestContext.Current.CancellationToken);

            // While the transfer is open the file exists and is a real mp4 container.
            await WaitForFileAsync(files, job);
            var head = ReadHead(job.TempPath);

            Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(head, 4, 4));

            await run;
            await completed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            var finished = jobs.Find(job.Id);

            Assert.NotNull(finished);
            Assert.Equal(JobState.Done, finished.State);
            Assert.Equal(MetaFixtures.Media.Length, finished.BytesWritten);
            Assert.Equal("video/mp4", finished.ContentType);

            // The promise: no file survives, and the deletion is audited with the byte count.
            Assert.False(files.Exists(job.TempPath));
            Assert.Empty(files.Enumerate());
            Assert.Contains(audit.Records, record => record.JobId == job.Id && record.Bytes == MetaFixtures.Media.Length);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void The_recorded_media_is_a_real_mp4()
    {
        var head = new byte[12];
        MetaFixtures.Media.AsSpan(0, 12).CopyTo(head);

        Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(head, 4, 4));
        Assert.True(MetaFixtures.Media.Length > 100_000, $"the recorded mp4 is {MetaFixtures.Media.Length} bytes");
    }

    private static async Task<MediaDescriptor> DescriptorAsync()
    {
        var adapter = new MetaAdapter(
            new RecordedBrowserSessionPool().Document(MetaFixtures.DocumentHtml),
            new MetaMediaIndex(TimeProvider.System));

        await foreach (var _ in adapter.SearchAsync(
            new AdQuery(
                Keyword.Create("nike"),
                CountryCode.Egypt,
                new DateRange(new DateOnly(2026, 9, 14), new DateOnly(2026, 12, 13)),
                ResultsPerSource: 150,
                VideoOnly: true),
            TestContext.Current.CancellationToken))
        {
        }

        return await adapter.ResolveMediaAsync(
            new AdRef(SourceId.Meta, SourceSurface.AdLibrary, MetaCardMapper.InternalKey(MetaFixtures.VideoAdId)),
            TestContext.Current.CancellationToken);
    }

    private static async Task WaitForFileAsync(TempFileStore files, DownloadJob job)
    {
        for (var attempt = 0; attempt < 500; attempt++)
        {
            if (files.Exists(job.TempPath) && files.Length(job.TempPath) > 0)
            {
                return;
            }

            await Task.Delay(10).ConfigureAwait(false);
        }

        throw new TimeoutException("The temporary file never reached the recorded media's length.");
    }

    private static byte[] ReadHead(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var head = new byte[12];
        stream.ReadExactly(head);

        return head;
    }

    /// <summary>The recorded mp4 served from memory, with the length and range behaviour a CDN has.</summary>
    private sealed class RecordedMediaHost : HttpMessageHandler
    {
        private readonly byte[] _body;

        internal RecordedMediaHost(byte[] body)
        {
            _body = body;
            BaseAddress = new Uri("https://video.example.test/");
        }

        internal Uri BaseAddress { get; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(request);

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new SlowStream(_body)),
            };

            response.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
            response.Content.Headers.ContentLength = _body.Length;
            response.Headers.AcceptRanges.Add("bytes");

            return Task.FromResult(response);
        }

        /// <summary>The body in small pieces, so a test can look at the file while it is being written.</summary>
        private sealed class SlowStream : MemoryStream
        {
            internal SlowStream(byte[] body)
                : base(body)
            {
            }

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await Task.Delay(20, cancellationToken).ConfigureAwait(false);

                return await base.ReadAsync(buffer[..Math.Min(buffer.Length, 32 * 1024)], cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
