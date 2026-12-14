using AdVideoSearch.Domain.Jobs;
using System.Security.Cryptography;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// One refused state change: what the job was, what the caller asked for, and the version it was
/// asked at. The relay records these instead of throwing, because a refusal is the correct outcome
/// when two deletion triggers race (design 8.4) and it has to be visible afterwards.
/// </summary>
public sealed record StateRefusal(Guid JobId, JobState From, JobState To, int Version, DateTimeOffset At);

/// <summary>
/// The job list, the owner check every route goes through (design 8.2, criterion 7), and the one
/// place a job's state can change. M1 keeps the rows in process; the Postgres rows are still ahead,
/// and this type is the seam.
/// </summary>
public sealed class DownloadJobStore
{
    private readonly Dictionary<Guid, DownloadJob> _jobs = [];
    private readonly List<StateRefusal> _refusals = [];
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;

    public DownloadJobStore(TimeProvider clock) =>
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    /// <summary>Every refused transition, oldest first. The race tests read this.</summary>
    public IReadOnlyList<StateRefusal> Refusals
    {
        get
        {
            lock (_gate)
            {
                return _refusals.ToArray();
            }
        }
    }

    public DownloadJob Create(
        string userId,
        Uri mediaUrl,
        string contentType,
        bool supportsRange,
        DateTimeOffset now,
        TimeSpan maxAge,
        Func<Guid, string, string> pathFor)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(mediaUrl);
        ArgumentNullException.ThrowIfNull(pathFor);

        var id = Guid.NewGuid();
        var token = NewToken();

        var job = new DownloadJob(
            id,
            userId,
            token,
            pathFor(id, token),
            mediaUrl,
            contentType,
            supportsRange,
            now,
            now + maxAge);

        lock (_gate)
        {
            _jobs.Add(job.Id, job);
        }

        return job;
    }

    /// <summary>The job when the caller owns it and holds its token, otherwise null (403 or 404).</summary>
    public DownloadJob? Find(Guid id, string? token, string? userId)
    {
        lock (_gate)
        {
            if (!_jobs.TryGetValue(id, out var job))
            {
                return null;
            }

            return string.Equals(job.Token, token, StringComparison.Ordinal)
                && string.Equals(job.UserId, userId, StringComparison.Ordinal)
                    ? job
                    : null;
        }
    }

    public DownloadJob? Find(Guid id)
    {
        lock (_gate)
        {
            return _jobs.GetValueOrDefault(id);
        }
    }

    public IReadOnlyList<DownloadJob> All()
    {
        lock (_gate)
        {
            return _jobs.Values.ToArray();
        }
    }

    /// <summary>
    /// Bytes held for one user, which is what the per-user cap is checked against. Only jobs that can
    /// still own a file count: every terminal transition deletes the file, so a finished download
    /// releases its bytes. Summing every job ever created would drift to the cap and block a user
    /// who has nothing on disk.
    /// </summary>
    public long BytesFor(string userId)
    {
        lock (_gate)
        {
            return _jobs.Values
                .Where(job => string.Equals(job.UserId, userId, StringComparison.Ordinal))
                .Where(HoldsBytes)
                .Sum(job => job.BytesWritten);
        }
    }

    public long TotalBytes()
    {
        lock (_gate)
        {
            return _jobs.Values.Where(HoldsBytes).Sum(job => job.BytesWritten);
        }
    }

    private static bool HoldsBytes(DownloadJob job) =>
        job.State is JobState.Queued or JobState.WaitingForCapacity or JobState.Running or JobState.Paused or JobState.Ready;

    /// <summary>Mutates one job's numbers under the store's lock. It cannot change the state.</summary>
    public void Update(Guid id, Action<DownloadJob> change)
    {
        lock (_gate)
        {
            if (_jobs.TryGetValue(id, out var job))
            {
                change(job);
            }
        }
    }

    /// <summary>
    /// The only way a job changes state, and the only place a state change is refused. The
    /// transition is checked against <see cref="JobStateMachine"/> under the lock, so two callers
    /// that both believe they own the job produce exactly one winner.
    /// </summary>
    public bool TryTransition(Guid id, JobState next, string? fault = null)
    {
        lock (_gate)
        {
            if (!_jobs.TryGetValue(id, out var job))
            {
                return false;
            }

            if (!job.TryApplyState(next))
            {
                _refusals.Add(new StateRefusal(job.Id, job.State, next, job.Version, _clock.GetUtcNow()));

                return false;
            }

            if (fault is not null)
            {
                job.LastFault = fault;
            }

            return true;
        }
    }

    /// <summary>
    /// A terminal transition and the deletion it implies, as one step. The winner of the transition
    /// runs <paramref name="deleteAndAudit"/> under the same lock; the loser gets false and must do
    /// nothing at all, which is what keeps one file from being deleted and audited twice and what
    /// stops a swept job from being marked Done afterwards.
    /// </summary>
    public bool Settle(
        Guid id,
        JobState next,
        string? fault,
        Func<DownloadJob, bool> deleteAndAudit,
        JobState? onlyFrom = null)
    {
        ArgumentNullException.ThrowIfNull(deleteAndAudit);

        lock (_gate)
        {
            if (!_jobs.TryGetValue(id, out var job))
            {
                return false;
            }

            // A caller that names the state it expects gets a compare-and-set, which is how the
            // transfer's own cancel refuses to delete a file the batch has just paused.
            if (onlyFrom is { } expected && job.State != expected)
            {
                _refusals.Add(new StateRefusal(job.Id, job.State, next, job.Version, _clock.GetUtcNow()));

                return false;
            }

            if (!job.TryApplyState(next))
            {
                _refusals.Add(new StateRefusal(job.Id, job.State, next, job.Version, _clock.GetUtcNow()));

                return false;
            }

            if (fault is not null)
            {
                job.LastFault = fault;
            }

            deleteAndAudit(job);

            return true;
        }
    }

    /// <summary>
    /// The moment the client last read a byte, which is what the abandonment detector measures
    /// (criterion 4). A server-driven batch transfer beats this itself as it writes.
    /// </summary>
    public void MarkClientRead(Guid id, DateTimeOffset at) => Update(id, job => job.LastClientReadAt = at);

    private static string NewToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
}
