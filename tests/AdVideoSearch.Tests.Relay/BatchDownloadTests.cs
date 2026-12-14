using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;
using AdVideoSearch.Tests.Relay.Support;

namespace AdVideoSearch.Tests.Relay;

/// <summary>
/// The batch path (design 8.5, M5): a queue walked in order, one streamed archive, and a pause that
/// keeps its place and its bytes.
/// </summary>
public sealed class BatchDownloadTests
{
    private static readonly TimeSpan Parked = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task A_batch_delivers_every_item_in_queue_order_into_one_archive()
    {
        using var fixture = new RelayFixture();
        var batch = fixture.Batches.Create("user-1", "ad-video-batch", BatchSupport.Specs(3)).Batch;
        Assert.NotNull(batch);

        var output = new RecordingStream();
        var state = await fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        Assert.Equal(BatchState.Completed, state);

        // The queue order is the request order, and nothing was fetched out of turn.
        Assert.Equal(["Meta:1", "Meta:2", "Meta:3"], fixture.Resolver.Resolved);

        var entries = BatchSupport.Entries(output.ToArray());

        // Three files in order, then the two manifests, so extracting gives the folder an editor
        // can open (design 8.5).
        Assert.Equal(5, entries.Count);
        Assert.Equal("0001_Meta_1001_Advertiser-1_2026-11-01.mp4", entries[0].Name);
        Assert.Equal("0002_Meta_1002_Advertiser-2_2026-11-02.mp4", entries[1].Name);
        Assert.Equal("0003_Meta_1003_Advertiser-3_2026-11-03.mp4", entries[2].Name);
        Assert.Equal(BatchRunner.ManifestCsv, entries[3].Name);
        Assert.Equal(BatchRunner.ManifestJson, entries[4].Name);
        Assert.All(entries.Take(3), entry => Assert.Equal(RelayFixture.MediaBytes.Length, entry.Bytes.Length));

        // The delivered files are the media itself, byte for byte.
        Assert.Equal(RelayFixture.MediaBytes, entries[0].Bytes);

        Assert.All(batch.Items, item => Assert.Equal(JobState.Done, item.Job!.State));
        Assert.All(batch.Items, item => Assert.Equal(1, item.DeliveredInAttempt));
        Assert.Empty(fixture.FilesOnDisk());
        Assert.Equal(3, fixture.Audit.Records.Count(record => record.Reason == DeletionReason.Completed));
    }

    [Fact]
    public async Task The_archive_streams_each_entry_as_it_completes()
    {
        using var fixture = new RelayFixture();

        // Sampled at the moment each item is resolved: what was on disk, and how much had already
        // reached the browser.
        var samples = new List<(string Key, int Files, long Streamed)>();
        var output = new RecordingStream();

        fixture.Resolver.Before = adRef =>
        {
            samples.Add((adRef.InternalKey, fixture.FilesOnDisk().Length, output.Length2));

            return Task.CompletedTask;
        };

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(3)).Batch;
        Assert.NotNull(batch);

        await fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        Assert.Equal(3, samples.Count);

        // The first item is fetched into an empty directory with nothing streamed yet.
        Assert.Equal(0, samples[0].Files);
        Assert.Equal(0, samples[0].Streamed);

        // By the time the second item is fetched, the first entry is already out and its file is
        // already deleted: the archive is written as entries complete, not assembled afterwards.
        Assert.True(samples[1].Streamed > 0, "no bytes reached the browser before the second fetch");
        Assert.Equal(0, samples[1].Files);
        Assert.True(samples[2].Streamed > samples[1].Streamed);

        // At most one temporary file existed at any sampled moment, and none at the end.
        Assert.All(samples, sample => Assert.InRange(sample.Files, 0, 1));
        Assert.Empty(fixture.FilesOnDisk());

        // Nothing was written to our disk as an archive: the only files the relay ever had were the
        // per-item partial files, and they are gone.
        Assert.DoesNotContain(
            Directory.EnumerateFiles(fixture.Root, "*", SearchOption.AllDirectories),
            path => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_paused_batch_keeps_its_place_and_its_file()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(15), ChunkSize: 256));

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(2)).Batch;
        Assert.NotNull(batch);

        var output = new RecordingStream();
        var run = fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        await RelayFixture.WaitUntilAsync(() => batch.Items[0].Job?.BytesWritten > 0, "the first item never started");

        Assert.True(batch.Pause());

        var first = batch.Items[0].Job;
        Assert.NotNull(first);

        await RelayFixture.WaitUntilAsync(
            () => first.State is JobState.Paused,
            "the transfer never parked").WaitAsync(Parked, TestContext.Current.CancellationToken);

        var pausedBytes = first.BytesWritten;

        Assert.InRange(pausedBytes, 1, RelayFixture.MediaBytes.Length - 1);
        Assert.True(fixture.Files.Exists(first.TempPath), "a pause must keep the partial file");

        // A pause deletes nothing and delivers nothing.
        Assert.Empty(fixture.Audit.Records);
        Assert.Equal(0, output.Length2);
        Assert.Single(fixture.FilesOnDisk());

        // The queue has not moved on while it is paused: one item was ever fetched.
        await Task.Delay(150, TestContext.Current.CancellationToken);
        Assert.Single(fixture.Resolver.Resolved);
        Assert.Equal(0, output.Length2);

        Assert.True(batch.Resume());

        var state = await run.WaitAsync(Parked, TestContext.Current.CancellationToken);

        Assert.Equal(BatchState.Completed, state);

        var entries = BatchSupport.Entries(output.ToArray());

        // The resumed item is complete and not doubled: the Range request continued the file rather
        // than appending a second copy of what had already arrived.
        Assert.Equal(RelayFixture.MediaBytes.Length, entries[0].Bytes.Length);
        Assert.Equal(RelayFixture.MediaBytes, entries[0].Bytes);
        Assert.Equal(["Meta:1", "Meta:2"], fixture.Resolver.Resolved);
        Assert.Empty(fixture.FilesOnDisk());
    }

    [Fact]
    public async Task A_resumed_item_asks_the_source_for_a_range_from_its_byte_count()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(15), ChunkSize: 256));

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(1)).Batch;
        Assert.NotNull(batch);

        var output = new RecordingStream();
        var run = fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        await RelayFixture.WaitUntilAsync(() => batch.Items[0].Job?.BytesWritten > 0, "the first item never started");

        Assert.True(batch.Pause());
        await RelayFixture.WaitUntilAsync(
            () => batch.Items[0].Job!.State is JobState.Paused,
            "the transfer never parked").WaitAsync(Parked, TestContext.Current.CancellationToken);

        var pausedBytes = batch.Items[0].Job!.BytesWritten;
        Assert.True(batch.Resume());

        await run.WaitAsync(Parked, TestContext.Current.CancellationToken);

        // The first request had nothing to resume; the second asked for exactly the bytes it lacked,
        // because the descriptor said this platform supports ranges.
        Assert.Equal(2, fixture.Host.RangeHeaders.Count);
        Assert.Null(fixture.Host.RangeHeaders[0]);
        Assert.Equal($"bytes={pausedBytes}-", fixture.Host.RangeHeaders[1]);
        Assert.Equal(RelayFixture.MediaBytes.Length, BatchSupport.Entries(output.ToArray())[0].Bytes.Length);
    }

    [Fact]
    public async Task A_source_without_range_support_restarts_the_item_from_zero()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(15), ChunkSize: 256));
        fixture.Resolver.SupportsRange = false;

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(1)).Batch;
        Assert.NotNull(batch);

        var output = new RecordingStream();
        var run = fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        await RelayFixture.WaitUntilAsync(() => batch.Items[0].Job?.BytesWritten > 0, "the first item never started");

        Assert.True(batch.Pause());
        await RelayFixture.WaitUntilAsync(
            () => batch.Items[0].Job!.State is JobState.Paused,
            "the transfer never parked").WaitAsync(Parked, TestContext.Current.CancellationToken);

        Assert.True(batch.Resume());
        await run.WaitAsync(Parked, TestContext.Current.CancellationToken);

        // No Range was sent, because the platform said it would not honour one, and the file was
        // restarted rather than appended to.
        Assert.All(fixture.Host.RangeHeaders, header => Assert.Null(header));
        Assert.Equal(RelayFixture.MediaBytes.Length, BatchSupport.Entries(output.ToArray())[0].Bytes.Length);
        Assert.Equal(RelayFixture.MediaBytes, BatchSupport.Entries(output.ToArray())[0].Bytes);
    }

    [Fact]
    public async Task A_pause_longer_than_the_ceiling_costs_the_bytes_and_the_resume_starts_from_zero()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(15), ChunkSize: 256));

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(1)).Batch;
        Assert.NotNull(batch);

        var output = new RecordingStream();
        var run = fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        await RelayFixture.WaitUntilAsync(() => batch.Items[0].Job?.BytesWritten > 0, "the first item never started");

        Assert.True(batch.Pause());
        await RelayFixture.WaitUntilAsync(
            () => batch.Items[0].Job!.State is JobState.Paused,
            "the transfer never parked").WaitAsync(Parked, TestContext.Current.CancellationToken);

        var job = batch.Items[0].Job!;

        // Pausing keeps the file, and the hour ceiling still applies to it: the pause does not stop
        // the clock. This is the sentence the README states, asserted.
        Assert.True(fixture.Files.Exists(job.TempPath));

        fixture.Clock.Set(fixture.Files.CreatedAt(job.TempPath));
        fixture.Clock.Advance(TimeSpan.FromMinutes(61));

        Assert.Equal(1, fixture.Sweeper.SweepExpired());
        Assert.Equal(JobState.Expired, job.State);
        Assert.False(fixture.Files.Exists(job.TempPath));
        Assert.Contains(fixture.Audit.Records, record => record.JobId == job.Id && record.Reason == DeletionReason.Expired);

        Assert.True(batch.Resume());
        var state = await run.WaitAsync(Parked, TestContext.Current.CancellationToken);

        Assert.Equal(BatchState.Completed, state);

        // Resume never pretends: the item started again from zero, and it says so.
        Assert.True(batch.Items[0].RestartedFromZero);
        Assert.Equal(["Meta:1", "Meta:1"], fixture.Resolver.Resolved);
        Assert.All(fixture.Host.RangeHeaders, header => Assert.Null(header));
        Assert.Equal(RelayFixture.MediaBytes, BatchSupport.Entries(output.ToArray())[0].Bytes);
    }

    [Fact]
    public async Task A_refused_ad_is_named_in_the_manifest_and_the_others_still_arrive()
    {
        using var fixture = new RelayFixture();
        fixture.Resolver.Refuse("Meta:2", "This ad plays in a preview only. There is no file to download.");

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(3)).Batch;
        Assert.NotNull(batch);

        var output = new RecordingStream();
        var state = await fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        // Two files arrived, so the batch completed; the third is a labelled gap, not a failure.
        Assert.Equal(BatchState.Completed, state);
        Assert.Equal(
            "This ad plays in a preview only. There is no file to download.",
            batch.Items[1].Refusal);

        var entries = BatchSupport.Entries(output.ToArray());

        // The refused item takes no entry: two files, then the manifests.
        Assert.Equal(4, entries.Count);
        Assert.Equal("0001_Meta_1001_Advertiser-1_2026-11-01.mp4", entries[0].Name);
        Assert.Equal("0003_Meta_1003_Advertiser-3_2026-11-03.mp4", entries[1].Name);

        var manifest = BatchSupport.Text(output.ToArray(), BatchRunner.ManifestCsv);

        Assert.Contains("2,,Meta,1002,Advertiser 2,2026-11-02,0,Refused,", manifest, StringComparison.Ordinal);
        Assert.Empty(fixture.FilesOnDisk());
    }

    [Fact]
    public void A_batch_above_the_cap_is_refused_with_a_sentence()
    {
        using var fixture = new RelayFixture();

        var tooMany = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(21));

        Assert.Null(tooMany.Batch);
        Assert.Contains("20", tooMany.Refusal, StringComparison.Ordinal);

        var atTheCap = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(20));

        Assert.NotNull(atTheCap.Batch);
        Assert.Equal(20, atTheCap.Batch.Items.Count);

        var empty = fixture.Batches.Create("user-1", "batch", []);

        Assert.Null(empty.Batch);
        Assert.NotNull(empty.Refusal);
    }

    [Fact]
    public async Task Per_item_progress_is_the_transfers_own_byte_count()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(15), ChunkSize: 256));

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(1)).Batch;
        Assert.NotNull(batch);

        var output = new RecordingStream();
        var run = fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        await RelayFixture.WaitUntilAsync(
            () => batch.Items[0].Job is { BytesWritten: > 0, BytesExpected: > 0 },
            "the item never reported progress").WaitAsync(Parked, TestContext.Current.CancellationToken);

        var item = batch.Items[0];

        Assert.Equal(RelayFixture.MediaBytes.Length, item.BytesExpected);
        Assert.InRange(item.Bytes, 1, RelayFixture.MediaBytes.Length);

        await run.WaitAsync(Parked, TestContext.Current.CancellationToken);

        Assert.Equal(RelayFixture.MediaBytes.Length, item.Bytes);
        Assert.Equal(JobState.Done, item.Job!.State);
    }
}
