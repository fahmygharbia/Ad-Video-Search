namespace AdVideoSearch.Domain.Jobs;

/// <summary>
/// Which batch states may follow which (design 8.5). A batch is paused, resumed and cancelled by
/// the user while its archive is streaming, so the same compare-and-set discipline the job states
/// use applies here.
/// </summary>
public static class BatchStateMachine
{
    private static readonly IReadOnlyDictionary<BatchState, BatchState[]> Allowed =
        new Dictionary<BatchState, BatchState[]>
        {
            [BatchState.Queued] = [BatchState.Running, BatchState.Paused, BatchState.Cancelled, BatchState.Failed],

            [BatchState.Running] =
            [
                BatchState.Paused,
                BatchState.Completed,
                BatchState.Cancelled,
                BatchState.Abandoned,
                BatchState.Failed,
            ],

            // A paused batch resumes, and it can still be cancelled or abandoned: pausing holds the
            // queue open, it does not freeze the deletion triggers.
            [BatchState.Paused] = [BatchState.Running, BatchState.Cancelled, BatchState.Abandoned, BatchState.Completed, BatchState.Failed],

            // An abandoned batch keeps every remaining item's place, so a second archive request
            // continues it rather than starting over.
            [BatchState.Abandoned] = [BatchState.Running, BatchState.Cancelled, BatchState.Completed, BatchState.Failed],

            [BatchState.Completed] = [],
            [BatchState.Cancelled] = [],
            [BatchState.Failed] = [],
        };

    public static bool CanTransition(BatchState from, BatchState to) =>
        Allowed.TryGetValue(from, out var next) && Array.IndexOf(next, to) >= 0;

    public static bool IsTerminal(BatchState state) =>
        state is BatchState.Completed or BatchState.Cancelled or BatchState.Failed;
}
