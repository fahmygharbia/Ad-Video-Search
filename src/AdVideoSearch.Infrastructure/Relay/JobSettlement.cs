using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// The one place a job ends (design 8.4). Every deletion trigger goes through a method here, and
/// every method here does two things as a single step under the store's lock: it moves the job to
/// the state the trigger implies, and, for the triggers that delete, it deletes the file and writes
/// the audit line.
/// </summary>
/// <remarks>
/// This type is the fix for the M1 race. In M1 the sweeper deleted the file and set the job Failed
/// while the transfer, still running, later wrote Done over it, so a file deleted at the hour
/// ceiling could be reported as delivered. Now the transition is the decision: whoever wins it
/// deletes and audits, and the loser is refused and does nothing. Because every state a deletion
/// ends in is terminal (see <see cref="JobStateMachine"/>), a refused transfer cannot mark a swept
/// job Done.
/// </remarks>
public sealed class JobSettlement
{
    private readonly DownloadJobStore _jobs;
    private readonly TempFileStore _files;
    private readonly IDeletionAudit _audit;
    private readonly TimeProvider _clock;

    public JobSettlement(
        DownloadJobStore jobs,
        TempFileStore files,
        IDeletionAudit audit,
        TimeProvider clock)
    {
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>Queued, waiting or paused into Running. The transfer is the only caller.</summary>
    public bool TryStart(Guid id) => _jobs.TryTransition(id, JobState.Running);

    /// <summary>The byte budget had no room, so the job waits instead of starting (criterion 8).</summary>
    public bool TryWaitForCapacity(Guid id) => _jobs.TryTransition(id, JobState.WaitingForCapacity);

    /// <summary>
    /// A pause keeps the file (design 8.3): this transition deletes nothing, which is exactly why a
    /// paused batch still holds a temporary file and the hour ceiling still applies to it.
    /// </summary>
    public bool TryPause(Guid id) => _jobs.TryTransition(id, JobState.Paused);

    /// <summary>The transfer finished and the file is held for the archive, not yet delivered.</summary>
    public bool TryReady(Guid id) => _jobs.TryTransition(id, JobState.Ready);

    /// <summary>Delivered: the file is deleted before this returns, so a Done job never owns one.</summary>
    public bool TryComplete(Guid id) =>
        _jobs.Settle(id, JobState.Done, null, job => DeleteFile(job.Id, job.TempPath, DeletionReason.Completed));

    /// <summary>The transfer failed; the partial file goes and the audit says why.</summary>
    public bool TryFail(Guid id, string fault) =>
        _jobs.Settle(id, JobState.Failed, fault, job => DeleteFile(job.Id, job.TempPath, DeletionReason.Failed));

    /// <summary>Cancel is a deletion trigger, not a pause (design 8.4).</summary>
    public bool TryCancel(Guid id) =>
        _jobs.Settle(id, JobState.Cancelled, null, job => DeleteFile(job.Id, job.TempPath, DeletionReason.Cancelled));

    /// <summary>
    /// The client stopped reading (criterion 4). The row survives, so the item stays resumable.
    /// </summary>
    public bool TryAbandon(Guid id, string? fault = null) =>
        _jobs.Settle(id, JobState.Abandoned, fault, job => DeleteFile(job.Id, job.TempPath, DeletionReason.Abandoned));

    /// <summary>
    /// The maximum age (criterion 5), even mid-stream and even while paused. The byte count is reset
    /// because the file is gone: a resume after this starts from zero and says so.
    /// </summary>
    public bool TryExpire(Guid id) =>
        _jobs.Settle(id, JobState.Expired, "took too long, retry", job =>
        {
            var deleted = DeleteFile(job.Id, job.TempPath, DeletionReason.Expired);
            job.BytesWritten = 0;
            job.BytesExpected = null;

            return deleted;
        });

    /// <summary>
    /// A cancel that only wins if the job is still transferring. The transfer calls this when its own
    /// token fires: a job the batch already paused is not cancelled by a token it happens to share,
    /// because the compare-and-set on the state refuses it.
    /// </summary>
    public bool TryCancelRunning(Guid id) =>
        _jobs.Settle(id, JobState.Cancelled, null, job => DeleteFile(job.Id, job.TempPath, DeletionReason.Cancelled), JobState.Running);

    /// <summary>
    /// Deletes one file and writes the audit line that proves it (criterion 9). A deletion with no
    /// file that existed is itself a failure, so it writes no line: a sweep that got there first
    /// must not look like a second deletion.
    /// </summary>
    public bool DeleteFile(Guid jobId, string path, DeletionReason reason)
    {
        if (!_files.Exists(path))
        {
            return false;
        }

        var bytes = _files.Length(path);
        _files.Delete(path);

        if (_files.Exists(path))
        {
            throw new InvalidOperationException($"The temporary file for job {jobId} survived deletion.");
        }

        // The job's own directory goes with its file, so a finished batch leaves nothing at all
        // rather than a tree of empty directories. Only this job's directory is touched, which keeps
        // it safe while another job is being created.
        _files.RemoveDirectory(path);

        _audit.Record(new DeletionRecord(jobId, bytes, reason, _clock.GetUtcNow()));

        return true;
    }
}
