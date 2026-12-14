using AdVideoSearch.Domain.Jobs;
using System.Diagnostics;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;
using AdVideoSearch.Tests.Relay.Support;

namespace AdVideoSearch.Tests.Relay;

/// <summary>
/// The deletion contract (design 8.4, criteria 2 to 5 and 9) as it holds on the batch path: when a
/// batch completes, when it is paused, resumed, cancelled and abandoned. A batch holds one file per
/// item in flight and nothing else, so these tests assert the directory, not a promise.
/// </summary>
public sealed class BatchDeletionTests
{
    private static readonly TimeSpan Parked = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task A_completed_batch_leaves_no_file()
    {
        // Criterion 2 with a real batch: twenty items, one archive, an empty directory afterwards.
        using var fixture = new RelayFixture();
        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(20)).Batch;
        Assert.NotNull(batch);

        var output = new RecordingStream();
        var state = await fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        Assert.Equal(BatchState.Completed, state);
        Assert.Empty(fixture.FilesOnDisk());
        Assert.Empty(Directory.EnumerateDirectories(fixture.Root));
        Assert.All(batch.Items, item => Assert.False(fixture.Files.Exists(item.Job!.TempPath)));
        Assert.Equal(20, fixture.Audit.Records.Count(record => record.Reason == DeletionReason.Completed));
    }

    [Fact]
    public async Task A_paused_batch_holds_one_file_and_the_ceiling_still_applies()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(15), ChunkSize: 256));

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(3)).Batch;
        Assert.NotNull(batch);

        var output = new RecordingStream();
        var run = fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        await RelayFixture.WaitUntilAsync(() => batch.Items[0].Job?.BytesWritten > 0, "the first item never started");
        Assert.True(batch.Pause());
        await RelayFixture.WaitUntilAsync(
            () => batch.Items[0].Job!.State is JobState.Paused,
            "the transfer never parked").WaitAsync(Parked, TestContext.Current.CancellationToken);

        // A paused batch holds exactly one file: the item it stopped on. Nothing was accumulated
        // for the items it has not reached.
        Assert.Single(fixture.FilesOnDisk());

        var job = batch.Items[0].Job!;
        fixture.Clock.Set(fixture.Files.CreatedAt(job.TempPath));
        fixture.Clock.Advance(TimeSpan.FromMinutes(61));

        // The ceiling does not care that the batch is paused.
        Assert.Equal(1, fixture.Sweeper.SweepExpired());
        Assert.Equal(JobState.Expired, job.State);
        Assert.Empty(fixture.FilesOnDisk());
        Assert.Single(fixture.Audit.Records, record => record.JobId == job.Id && record.Reason == DeletionReason.Expired);

        Assert.True(batch.Resume());
        await run.WaitAsync(Parked, TestContext.Current.CancellationToken);

        // The resumed batch finished and left nothing behind, and the item that was swept says so.
        Assert.True(batch.Items[0].RestartedFromZero);
        Assert.Empty(fixture.FilesOnDisk());
        Assert.Equal(BatchState.Completed, batch.State);
    }

    [Fact]
    public async Task A_cancelled_batch_deletes_its_files_within_one_second()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(20), ChunkSize: 256));

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(3)).Batch;
        Assert.NotNull(batch);

        var output = new RecordingStream();
        var run = fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        await RelayFixture.WaitUntilAsync(() => batch.Items[0].Job?.BytesWritten > 0, "the first item never started");

        var stopwatch = Stopwatch.StartNew();
        Assert.True(batch.Cancel());

        await RelayFixture.WaitUntilAsync(
            () => fixture.FilesOnDisk().Length == 0,
            "the cancelled file was never deleted").WaitAsync(Parked, TestContext.Current.CancellationToken);

        stopwatch.Stop();
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"deletion took {stopwatch.Elapsed}");

        var state = await run.WaitAsync(Parked, TestContext.Current.CancellationToken);

        Assert.Equal(BatchState.Cancelled, state);
        Assert.Contains(fixture.Audit.Records, record => record.Reason == DeletionReason.Cancelled);
        Assert.Empty(fixture.FilesOnDisk());
    }

    [Fact]
    public async Task An_abandoned_archive_deletes_its_files_and_a_retry_resumes_per_entry()
    {
        using var fixture = new RelayFixture();

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(3)).Batch;
        Assert.NotNull(batch);

        var breakNow = false;

        // The reader goes away exactly when the second item is about to be fetched, so the first
        // entry is already in the archive and the second one never is.
        fixture.Resolver.Before = adRef =>
        {
            if (string.Equals(adRef.InternalKey, "Meta:2", StringComparison.Ordinal))
            {
                breakNow = true;
            }

            return Task.CompletedTask;
        };

        var output = new RecordingStream { Break = _ => breakNow };
        var run = fixture.Runner.ArchiveAsync(batch, output, TestContext.Current.CancellationToken);

        var state = await run.WaitAsync(Parked, TestContext.Current.CancellationToken);

        Assert.Equal(BatchState.Abandoned, state);
        Assert.True(batch.Items[0].IsDelivered);

        // Criterion 4 on the batch path: the file the archive still held is deleted, and the item's
        // row survives so the retry can pick it up.
        Assert.Equal(JobState.Abandoned, batch.Items[1].Job!.State);
        Assert.Empty(fixture.FilesOnDisk());
        Assert.Contains(fixture.Audit.Records, record => record.Reason == DeletionReason.Abandoned);

        // The retry is a new archive whose resume unit is the entry: the delivered item is not
        // fetched again, the abandoned one is.
        var retry = new RecordingStream();
        var again = await fixture.Runner.ArchiveAsync(batch, retry, TestContext.Current.CancellationToken);

        Assert.Equal(BatchState.Completed, again);
        Assert.Single(fixture.Resolver.Resolved, key => string.Equals(key, "Meta:1", StringComparison.Ordinal));
        Assert.Equal(2, fixture.Resolver.Resolved.Count(key => string.Equals(key, "Meta:2", StringComparison.Ordinal)));

        var entries = BatchSupport.Entries(retry.ToArray());

        Assert.Equal(4, entries.Count);
        Assert.Equal("0002_Meta_1002_Advertiser-2_2026-11-02.mp4", entries[0].Name);
        Assert.Equal(1, batch.Items[0].DeliveredInAttempt);
        Assert.Equal(2, batch.Items[1].DeliveredInAttempt);

        var manifest = BatchSupport.Text(retry.ToArray(), BatchRunner.ManifestJson);

        Assert.Contains("\"attempt\": 2", manifest, StringComparison.Ordinal);
        Assert.Empty(fixture.FilesOnDisk());
    }

    [Fact]
    public async Task Every_batch_deletion_is_auditable_and_none_is_written_twice()
    {
        using var fixture = new RelayFixture();
        fixture.Resolver.Refuse("Meta:2", "This ad plays in a preview only. There is no file to download.");

        var batch = fixture.Batches.Create("user-1", "batch", BatchSupport.Specs(3)).Batch;
        Assert.NotNull(batch);

        await fixture.Runner.ArchiveAsync(batch, new RecordingStream(), TestContext.Current.CancellationToken);

        // Two files existed, so two audit lines: one per file, with the byte count that landed. The
        // refused item never had a file, so it has no line at all.
        Assert.Equal(2, fixture.Audit.Records.Count);
        Assert.All(fixture.Audit.Records, record => Assert.NotEqual(Guid.Empty, record.JobId));
        Assert.All(fixture.Audit.Records, record => Assert.Equal(RelayFixture.MediaBytes.Length, record.Bytes));
        Assert.All(fixture.Audit.Records, record => Assert.Equal(DeletionReason.Completed, record.Reason));
        Assert.DoesNotContain(fixture.Audit.Records, record => record.JobId == batch.Items[1].Job?.Id);
    }
}
