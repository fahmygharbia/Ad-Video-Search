namespace AdVideoSearch.Domain.Jobs;

/// <summary>
/// The lifecycle of one download job (design 8.1 to 8.4, PRD 8.4). The members M5 added are
/// <see cref="Ready"/>, <see cref="Paused"/> and <see cref="Expired"/>, and each exists because the
/// batch path needs a state the single-item path never had:
/// <list type="bullet">
/// <item><see cref="Ready"/>: the transfer finished and its temporary file is held only long enough
/// to be copied into the archive (design 8.5). It is the one state where a finished transfer still
/// owns a file, and the hour ceiling applies to it like any other.</item>
/// <item><see cref="Paused"/>: the batch was paused mid-item. The partial file is kept, so a resume
/// continues with a Range request instead of starting over (design 8.3).</item>
/// <item><see cref="Expired"/>: the sweeper deleted the file at the hour ceiling. It is terminal, and
/// that is what stops a transfer that was still running from marking the job Done afterwards.</item>
/// </list>
/// </summary>
public enum JobState
{
    Queued = 1,
    WaitingForCapacity = 2,
    Running = 3,
    Done = 4,
    Failed = 5,
    Cancelled = 6,
    Abandoned = 7,

    /// <summary>The transfer finished and the file is held for the archive, and for nothing else.</summary>
    Ready = 8,

    /// <summary>The batch was paused; the partial file survives and the ceiling still applies.</summary>
    Paused = 9,

    /// <summary>The file was deleted at the maximum age. Terminal, so Done can never follow it.</summary>
    Expired = 10,
}
