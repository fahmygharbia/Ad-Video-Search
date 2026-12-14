using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;
using AdVideoSearch.Tests.Relay.Support;

namespace AdVideoSearch.Tests.Relay;

/// <summary>
/// The race M1 left open: the sweeper and a running transfer both writing the job's state, so a file
/// deleted at the hour ceiling could be reported Done afterwards. These tests reproduce it and prove
/// it cannot happen now.
/// </summary>
public sealed class StateRaceTests
{
    [Fact]
    public async Task A_transfer_the_sweeper_overtook_never_reports_the_job_done()
    {
        // The real interleaving: a transfer is writing when the ceiling deletes its file.
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(15), ChunkSize: 256));

        var job = fixture.Start();
        var completions = 0;
        fixture.Relay.Completed += (_, _) => completions++;

        var run = fixture.Relay.RunAsync(job, TestContext.Current.CancellationToken);

        await fixture.WaitForFileAsync(job);

        // Measure the ceiling from the file's own creation time, then push past it while the
        // transfer is still open.
        fixture.Clock.Set(fixture.Files.CreatedAt(job.TempPath));
        fixture.Clock.Advance(TimeSpan.FromMinutes(61));

        Assert.Equal(1, fixture.Sweeper.SweepExpired());
        Assert.Equal(JobState.Expired, job.State);
        Assert.False(fixture.Files.Exists(job.TempPath));

        // The transfer notices its claim is gone and finishes without writing a state of its own.
        await run;

        Assert.Equal(JobState.Expired, job.State);
        Assert.Equal(0, completions);
        Assert.Empty(fixture.FilesOnDisk());

        var lines = fixture.Audit.Records.Where(record => record.JobId == job.Id).ToArray();

        Assert.Single(lines);
        Assert.Equal(DeletionReason.Expired, lines[0].Reason);

        // The attempt to report the item failed afterwards is on the record, refused, not swallowed.
        Assert.Contains(
            fixture.Jobs.Refusals,
            refusal => refusal.JobId == job.Id && refusal.From == JobState.Expired);
    }

    [Fact]
    public void A_completion_that_arrives_after_the_sweep_is_refused()
    {
        // The exact sequence M1 got wrong: the bytes are all on disk, the sweeper takes the file,
        // and only then does the transfer try to settle the job.
        using var fixture = new RelayFixture();

        var job = fixture.Start();
        Assert.True(fixture.Settlement.TryStart(job.Id));

        using (var stream = fixture.Files.OpenAppend(job.TempPath))
        {
            stream.Write(RelayFixture.MediaBytes);
        }

        Assert.True(fixture.Settlement.TryReady(job.Id));
        Assert.Equal(JobState.Ready, job.State);

        fixture.Clock.Set(fixture.Files.CreatedAt(job.TempPath));
        fixture.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(1, fixture.Sweeper.SweepExpired());
        Assert.Equal(JobState.Expired, job.State);

        // The late completion: refused, so the job stays Expired and nothing is published as Done.
        Assert.False(fixture.Settlement.TryComplete(job.Id));
        Assert.Equal(JobState.Expired, job.State);

        var lines = fixture.Audit.Records.Where(record => record.JobId == job.Id).ToArray();

        Assert.Single(lines);
        Assert.Equal(DeletionReason.Expired, lines[0].Reason);
        Assert.DoesNotContain(fixture.Audit.Records, record => record.Reason == DeletionReason.Completed);
        Assert.False(fixture.Files.Exists(job.TempPath));
    }

    [Fact]
    public async Task The_sweeper_and_a_running_transfer_never_disagree()
    {
        // Twenty rounds of a real transfer racing a real sweep, released together. Every round must
        // end with exactly one deletion, exactly one audit line, and no Done without a deletion.
        for (var round = 0; round < 20; round++)
        {
            using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(1), ChunkSize: 512));

            var job = fixture.Start();
            var completions = 0;
            fixture.Relay.Completed += (_, _) => Interlocked.Increment(ref completions);

            var run = fixture.Relay.RunAsync(job, TestContext.Current.CancellationToken);

            await fixture.WaitForFileAsync(job);

            fixture.Clock.Set(fixture.Files.CreatedAt(job.TempPath));
            fixture.Clock.Advance(TimeSpan.FromMinutes(61));

            var sweep = Task.Run(fixture.Sweeper.SweepExpired, TestContext.Current.CancellationToken);
            await Task.WhenAll(run, sweep);

            var state = fixture.Jobs.Find(job.Id)!.State;
            var lines = fixture.Audit.Records.Where(record => record.JobId == job.Id).ToArray();

            Assert.Single(lines);
            Assert.False(fixture.Files.Exists(job.TempPath));
            Assert.True(
                state is JobState.Done or JobState.Expired,
                $"round {round} ended in {state}");

            if (state is JobState.Done)
            {
                Assert.Equal(DeletionReason.Completed, lines[0].Reason);
                Assert.Equal(1, completions);
            }
            else
            {
                Assert.Equal(DeletionReason.Expired, lines[0].Reason);
                Assert.Equal(0, completions);
            }
        }
    }

    [Fact]
    public async Task A_cancel_that_arrives_after_a_pause_keeps_the_file()
    {
        // Pause and cancel both end a transfer, and only one of them may delete the file. The pause
        // wins the state, so the cancel the transfer sees is refused rather than obeyed.
        using var fixture = new RelayFixture(host: new MediaHostOptions(ChunkDelay: TimeSpan.FromMilliseconds(20), ChunkSize: 256));

        var job = fixture.Start();
        using var cancellation = new CancellationTokenSource();
        var run = fixture.Relay.RunAsync(job, cancellation.Token);

        await fixture.WaitForFileAsync(job);

        Assert.True(fixture.Settlement.TryPause(job.Id));
        Assert.Equal(JobState.Paused, job.State);

        // The transfer's own cancel path names Running, so a paused job is untouched by it.
        Assert.False(fixture.Settlement.TryCancelRunning(job.Id));
        Assert.Equal(JobState.Paused, job.State);
        Assert.True(fixture.Files.Exists(job.TempPath));

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);

        // The file survives both the pause and the cancellation the transfer saw.
        Assert.Equal(JobState.Paused, job.State);
        Assert.True(fixture.Files.Exists(job.TempPath));
        Assert.Empty(fixture.Audit.Records);
    }
}
