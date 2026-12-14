namespace AdVideoSearch.Domain.Jobs;

/// <summary>
/// The lifecycle of one batch (design 8.5, M5). A batch is a queue of items in the order the user
/// selected them, and it is the unit pause, resume and cancel act on.
/// </summary>
public enum BatchState
{
    /// <summary>Accepted and not yet streaming: nothing has been fetched.</summary>
    Queued = 1,

    /// <summary>An archive request is driving the queue forward.</summary>
    Running = 2,

    /// <summary>The user paused it. Every item keeps its place and its partial file.</summary>
    Paused = 3,

    /// <summary>Every item was written into the archive.</summary>
    Completed = 4,

    /// <summary>The user cancelled it; every file it held was deleted.</summary>
    Cancelled = 5,

    /// <summary>The archive's reader went away; the remaining items keep their place.</summary>
    Abandoned = 6,

    /// <summary>Nothing was deliverable: every item was refused by its source.</summary>
    Failed = 7,
}
