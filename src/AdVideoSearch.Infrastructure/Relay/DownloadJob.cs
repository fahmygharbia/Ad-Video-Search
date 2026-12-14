using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// One download job and the only record that names a temporary file (design 8.2, 9.1). The row
/// never holds media; it holds the source's own URL for the length of the transfer so the relay
/// can resume against it.
/// </summary>
/// <remarks>
/// <see cref="State"/> has a private setter on purpose. Every state change goes through
/// <see cref="DownloadJobStore"/> and <see cref="JobStateMachine"/>, which is what makes the
/// sweeper-versus-transfer race impossible to reintroduce: there is no way for a caller to write a
/// state the job's own history forbids.
/// </remarks>
public sealed class DownloadJob
{
    internal DownloadJob(
        Guid id,
        string userId,
        string token,
        string tempPath,
        Uri mediaUrl,
        string contentType,
        bool supportsRange,
        DateTimeOffset createdAt,
        DateTimeOffset expiresAt)
    {
        Id = id;
        UserId = userId;
        Token = token;
        TempPath = tempPath;
        MediaUrl = mediaUrl;
        ContentType = contentType;
        SupportsRange = supportsRange;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
        State = JobState.Queued;
        LastClientReadAt = createdAt;
    }

    public Guid Id { get; }

    public string UserId { get; }

    /// <summary>The per-job token; a job id alone gets a 404 on every route (criterion 7).</summary>
    public string Token { get; }

    public string TempPath { get; internal set; }

    public Uri MediaUrl { get; }

    public string ContentType { get; }

    /// <summary>
    /// What the source said when the media was resolved (design 8.3): a resume sends
    /// <c>Range</c> only when the platform honours it, because a 200 answered to a Range request
    /// has to restart the file and a batch must not pretend it resumed.
    /// </summary>
    public bool SupportsRange { get; }

    public JobState State { get; private set; }

    /// <summary>
    /// Bumped on every accepted transition. A refused transition reports the version it was refused
    /// at, so the race test can point at the exact write that lost.
    /// </summary>
    public int Version { get; private set; }

    public long BytesWritten { get; internal set; }

    public long? BytesExpected { get; internal set; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset ExpiresAt { get; }

    public DateTimeOffset LastClientReadAt { get; internal set; }

    public int Attempts { get; internal set; }

    public string? LastFault { get; internal set; }

    /// <summary>
    /// Applies one state change. Called by <see cref="DownloadJobStore"/> under its lock, and by
    /// nothing else: <c>StateTransitionRuleTests</c> fails the build if another type calls it.
    /// </summary>
    internal bool TryApplyState(JobState next)
    {
        if (!JobStateMachine.CanTransition(State, next))
        {
            return false;
        }

        State = next;
        Version++;

        return true;
    }
}
