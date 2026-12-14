using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// The four time-based deletion triggers (design 8.4): the maximum age, abandonment, the orphan
/// sweep a new search triggers, and the startup sweep that runs before the readiness check passes.
/// </summary>
/// <remarks>
/// Every trigger ends at <see cref="JobSettlement"/>, so the sweeper never writes a job's state
/// itself. That is what stops the M1 race: a sweep that deletes a file settles the job in the same
/// step, and the transfer that was still running is refused when it tries to report the job Done.
/// </remarks>
public sealed class TempFileSweeper
{
    private readonly TempFileStore _files;
    private readonly DownloadJobStore _jobs;
    private readonly JobSettlement _settlement;
    private readonly TimeProvider _clock;
    private readonly RelayOptions _options;

    public TempFileSweeper(
        TempFileStore files,
        DownloadJobStore jobs,
        JobSettlement settlement,
        TimeProvider clock,
        RelayOptions options)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _settlement = settlement ?? throw new ArgumentNullException(nameof(settlement));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>True once the startup sweep has finished; readiness depends on it (criterion 6).</summary>
    public bool StartupSweepCompleted { get; private set; }

    /// <summary>
    /// Deletes anything past the maximum age, even mid-stream and even while a batch is paused
    /// (criterion 5). A paused item is not exempt: pausing keeps the file, it does not stop the
    /// clock, so a pause longer than the ceiling costs the bytes and the resume starts from zero.
    /// </summary>
    public int SweepExpired()
    {
        var now = _clock.GetUtcNow();
        var ceiling = TimeSpan.FromMinutes(_options.MaxAgeMinutes);
        var deleted = 0;

        foreach (var path in _files.Enumerate())
        {
            if (now - _files.CreatedAt(path) < ceiling)
            {
                continue;
            }

            var job = JobFor(path);

            if (job is null)
            {
                // No row names it: the process that wrote it is gone, so only the file can be settled.
                if (_settlement.DeleteFile(Guid.Empty, path, DeletionReason.Expired))
                {
                    deleted++;
                }

                continue;
            }

            if (_settlement.TryExpire(job.Id))
            {
                deleted++;
            }
        }

        _files.RemoveEmptyDirectories();

        return deleted;
    }

    /// <summary>
    /// Deletes the file of a job the client stopped reading for the abandonment window, keeps the
    /// row so the item stays resumable, and says so in the audit (criterion 4). A paused job is not
    /// abandoned: it is not reading because the user asked it to stop, and its place is kept.
    /// </summary>
    public int SweepAbandoned()
    {
        var now = _clock.GetUtcNow();
        var window = TimeSpan.FromSeconds(_options.AbandonSeconds);
        var deleted = 0;

        foreach (var job in _jobs.All())
        {
            if (job.State is not (JobState.Running or JobState.Queued))
            {
                continue;
            }

            if (now - job.LastClientReadAt < window)
            {
                continue;
            }

            if (!_files.Exists(job.TempPath))
            {
                continue;
            }

            if (_settlement.TryAbandon(job.Id, "the reader disconnected"))
            {
                deleted++;
            }
        }

        _files.RemoveEmptyDirectories();

        return deleted;
    }

    /// <summary>
    /// The crash recovery path (criterion 6): every file with no live job row, or past the
    /// ceiling, is deleted before readiness can pass.
    /// </summary>
    public int StartupSweep()
    {
        var now = _clock.GetUtcNow();
        var ceiling = TimeSpan.FromMinutes(_options.MaxAgeMinutes);
        var live = _jobs.All()
            .Where(job => job.State is JobState.Queued or JobState.Running or JobState.Abandoned or JobState.Paused or JobState.Ready)
            .Select(job => Path.GetFileName(job.TempPath))
            .ToHashSet(StringComparer.Ordinal);

        var deleted = 0;

        foreach (var path in _files.Enumerate())
        {
            var known = live.Contains(Path.GetFileName(path));
            var expired = now - _files.CreatedAt(path) >= ceiling;

            if (known && !expired)
            {
                continue;
            }

            var job = JobFor(path);

            if (job is not null && expired && _settlement.TryExpire(job.Id))
            {
                deleted++;

                continue;
            }

            if (_settlement.DeleteFile(job?.Id ?? Guid.Empty, path, DeletionReason.Recovered))
            {
                deleted++;
            }
        }

        _files.RemoveEmptyDirectories();
        StartupSweepCompleted = true;

        return deleted;
    }

    private DownloadJob? JobFor(string path) =>
        _jobs.All().FirstOrDefault(job => string.Equals(job.TempPath, path, StringComparison.Ordinal));
}
