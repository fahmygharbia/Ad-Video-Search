using AdVideoSearch.Domain.Jobs;
using System.Diagnostics;
using System.Net;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;
using AdVideoSearch.Tests.Relay.Support;

namespace AdVideoSearch.Tests.Relay;

/// <summary>
/// The ten deletion criteria from PRD 11.8, as design 11.3 names them. One test per criterion,
/// each named for it, each asserting the property rather than the implementation.
/// </summary>
public sealed class DeletionCriteriaTests
{
    [Fact]
    public async Task Completed_single_download_leaves_no_file()
    {
        using var fixture = new RelayFixture();
        var job = fixture.Start();
        var fileSeenBeforeCompletion = false;

        fixture.Relay.Completed += (_, completed) =>
            fileSeenBeforeCompletion = fixture.Files.Exists(completed.TempPath);

        await fixture.Relay.RunAsync(job, TestContext.Current.CancellationToken);

        Assert.Equal(JobState.Done, job.State);
        Assert.Equal(RelayFixture.MediaBytes.Length, job.BytesWritten);
        Assert.False(fileSeenBeforeCompletion, "the file must be gone before the completion event is published");
        Assert.Empty(fixture.FilesOnDisk());
    }

    [Fact]
    public async Task Completed_batch_leaves_no_file()
    {
        // M1 ships no batch feature; this is twenty items through the one code path a batch will
        // use, which is what the criterion is about.
        using var fixture = new RelayFixture();
        var jobs = Enumerable.Range(0, 20).Select(_ => fixture.Start()).ToArray();

        foreach (var job in jobs)
        {
            await fixture.Relay.RunAsync(job, TestContext.Current.CancellationToken);
        }

        Assert.Empty(fixture.FilesOnDisk());
        Assert.All(jobs, job => Assert.Equal(JobState.Done, job.State));
        Assert.All(jobs, job => Assert.False(fixture.Files.Exists(job.TempPath)));
        Assert.Equal(20, fixture.Audit.Records.Count(record => record.Reason == DeletionReason.Completed));
    }

    [Fact]
    public async Task Cancel_deletes_within_one_second()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(50)));
        var job = fixture.Start();

        using var cancellation = new CancellationTokenSource();
        var run = fixture.Relay.RunAsync(job, cancellation.Token);

        await fixture.WaitForFileAsync(job);

        var stopwatch = Stopwatch.StartNew();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        stopwatch.Stop();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), $"deletion took {stopwatch.Elapsed}");
        Assert.False(fixture.Files.Exists(job.TempPath));
        Assert.Equal(JobState.Cancelled, job.State);
        Assert.Contains(fixture.Audit.Records, record => record.Reason == DeletionReason.Cancelled);
    }

    [Fact]
    public async Task Abandonment_deletes_within_sixty_seconds()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(50)));
        var job = fixture.Start();

        using var cancellation = new CancellationTokenSource();
        var run = fixture.Relay.RunAsync(job, cancellation.Token);

        await fixture.WaitForFileAsync(job);

        // The client stops reading: no byte is read for longer than the window.
        fixture.Clock.Advance(TimeSpan.FromSeconds(61));
        var deleted = fixture.Sweeper.SweepAbandoned();

        Assert.Equal(1, deleted);
        Assert.False(fixture.Files.Exists(job.TempPath));
        Assert.Equal(JobState.Abandoned, job.State);
        Assert.Contains(fixture.Audit.Records, record => record.Reason == DeletionReason.Abandoned);

        // The row survives, so the item stays resumable rather than disappearing.
        Assert.NotNull(fixture.Jobs.Find(job.Id));

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public async Task One_hour_ceiling_holds()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(50)));
        var job = fixture.Start();

        using var cancellation = new CancellationTokenSource();
        var run = fixture.Relay.RunAsync(job, cancellation.Token);

        await fixture.WaitForFileAsync(job);

        // Measure the ceiling from the file's own creation time, which the file system owns.
        fixture.Clock.Set(fixture.Files.CreatedAt(job.TempPath));

        // At 59 minutes the file survives.
        fixture.Clock.Advance(TimeSpan.FromMinutes(59));
        Assert.Equal(0, fixture.Sweeper.SweepExpired());
        Assert.True(fixture.Files.Exists(job.TempPath));

        // At 60 minutes it goes, even though the stream is still open.
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(1, fixture.Sweeper.SweepExpired());
        Assert.False(fixture.Files.Exists(job.TempPath));
        Assert.Contains(fixture.Audit.Records, record => record.Reason == DeletionReason.Expired);
        Assert.Equal("took too long, retry", job.LastFault);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    [Fact]
    public void Crash_leaves_nothing_behind()
    {
        using var fixture = new RelayFixture();

        // A file written by the previous process: the job row that named it is gone with the
        // process, so nothing but the sweep can find it.
        var orphan = fixture.Files.CreatePath(Guid.NewGuid(), "crash-token");

        using (var stream = fixture.Files.OpenAppend(orphan))
        {
            stream.Write(RelayFixture.MediaBytes);
        }

        Assert.Single(fixture.FilesOnDisk());
        Assert.False(fixture.Sweeper.StartupSweepCompleted);

        var recovered = fixture.Sweeper.StartupSweep();

        Assert.Equal(1, recovered);
        Assert.Empty(fixture.FilesOnDisk());
        Assert.True(fixture.Sweeper.StartupSweepCompleted);
        Assert.Contains(fixture.Audit.Records, record => record.Reason == DeletionReason.Recovered);
    }

    [Fact]
    public async Task No_cross_user_access()
    {
        using var fixture = new RelayFixture();
        var job = fixture.Start("user-1");
        await fixture.Relay.RunAsync(job, TestContext.Current.CancellationToken);

        // The owner with the token is the only combination that resolves a job.
        Assert.NotNull(fixture.Jobs.Find(job.Id, job.Token, "user-1"));

        // A job id alone, another user's token, and another user's id all fail closed.
        Assert.Null(fixture.Jobs.Find(job.Id, null, "user-1"));
        Assert.Null(fixture.Jobs.Find(job.Id, job.Token, "user-2"));
        Assert.Null(fixture.Jobs.Find(job.Id, "00000000000000000000000000000000", "user-1"));
        Assert.Null(fixture.Jobs.Find(Guid.NewGuid(), job.Token, "user-1"));
    }

    [Fact]
    public async Task Disk_pressure_is_bounded()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(50)));
        fixture.Options.PerUserMaxBytes = 1024;
        fixture.Options.GlobalMaxBytes = 1_048_576;

        // A live transfer counts against its user's cap as it writes.
        var running = fixture.Start();
        using var cancellation = new CancellationTokenSource();
        var run = fixture.Relay.RunAsync(running, cancellation.Token);

        await fixture.WaitForFileAsync(running);

        Assert.False(fixture.Budget.CanStart("user-1"));

        // Another user still has room: the cap is per user, and the global cap is not reached.
        Assert.True(fixture.Budget.CanStart("user-2"));
        Assert.True(fixture.Jobs.TotalBytes() <= fixture.Options.GlobalMaxBytes);

        var queued = fixture.Start();
        fixture.Settlement.TryWaitForCapacity(queued.Id);

        Assert.Equal(JobState.WaitingForCapacity, queued.State);

        // Once the file is deleted its bytes stop counting, which is what lets one user run a batch
        // whose total is larger than their cap: the cap bounds the disk, not a lifetime total.
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        Assert.Equal(0, fixture.Jobs.BytesFor("user-1"));
        Assert.True(fixture.Budget.CanStart("user-1"));
        Assert.Empty(fixture.FilesOnDisk());
    }

    [Fact]
    public async Task Every_deletion_is_auditable()
    {
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(20)));

        // One completed transfer.
        var completed = fixture.Start();
        await fixture.Relay.RunAsync(completed, TestContext.Current.CancellationToken);

        // One abandoned transfer.
        var abandoned = fixture.Start();
        using var cancellation = new CancellationTokenSource();
        var run = fixture.Relay.RunAsync(abandoned, cancellation.Token);
        await fixture.WaitForFileAsync(abandoned);
        fixture.Clock.Advance(TimeSpan.FromSeconds(61));
        fixture.Sweeper.SweepAbandoned();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        // A job whose file never existed: the sweep must not invent an audit line for it.
        fixture.Start();
        fixture.Clock.Advance(TimeSpan.FromMinutes(61));
        fixture.Sweeper.SweepExpired();

        Assert.Equal(2, fixture.Audit.Records.Count);
        Assert.All(fixture.Audit.Records, record => Assert.NotEqual(Guid.Empty, record.JobId));

        var completedRecord = Assert.Single(fixture.Audit.Records, record => record.JobId == completed.Id);
        Assert.Equal(DeletionReason.Completed, completedRecord.Reason);
        Assert.Equal(RelayFixture.MediaBytes.Length, completedRecord.Bytes);

        var abandonedRecord = Assert.Single(fixture.Audit.Records, record => record.JobId == abandoned.Id);
        Assert.Equal(DeletionReason.Abandoned, abandonedRecord.Reason);
        Assert.True(abandonedRecord.Bytes > 0);
    }

    [Fact]
    public void Volume_is_not_backed_up()
    {
        var descriptor = File.ReadAllText(RepositoryRoot.Combine("docker-compose.yml"));

        // The temporary volume exists and declares both properties this criterion is about.
        Assert.Contains("temp-data:", descriptor, StringComparison.Ordinal);
        Assert.Contains("advideosearch.backup: \"none\"", descriptor, StringComparison.Ordinal);
        Assert.Contains("advideosearch.encryption-at-rest: \"required\"", descriptor, StringComparison.Ordinal);

        // Nothing in the deployment definition takes a copy of it: no service or volume whose
        // own key is a backup, snapshot or replication job.
        var declarations = descriptor
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => !line.StartsWith('#'))
            .ToArray();

        foreach (var forbidden in new[] { "backup:", "snapshot:", "replicas:", "s3://", "restic", "borg" })
        {
            Assert.DoesNotContain(
                declarations,
                line => line.StartsWith(forbidden, StringComparison.OrdinalIgnoreCase));
        }
    }
}
