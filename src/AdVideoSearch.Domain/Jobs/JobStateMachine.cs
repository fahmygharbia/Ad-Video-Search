namespace AdVideoSearch.Domain.Jobs;

/// <summary>
/// The one statement of which job states may follow which (design 8.4). Every state change in the
/// relay goes through <c>DownloadJobStore</c>, which asks this type, so a job cannot be moved into a
/// state its own history forbids.
/// </summary>
/// <remarks>
/// The rule that matters is the one M1 left implicit: every state a deletion leaves behind is
/// terminal. A file deleted at the hour ceiling lands in <see cref="JobState.Expired"/>, and no
/// transition out of <see cref="JobState.Expired"/> exists, so the transfer that was still running
/// cannot write <see cref="JobState.Done"/> afterwards. The same holds for
/// <see cref="JobState.Cancelled"/> and <see cref="JobState.Abandoned"/>, which are the other two
/// deletion triggers.
/// </remarks>
public static class JobStateMachine
{
    private static readonly IReadOnlyDictionary<JobState, JobState[]> Allowed =
        new Dictionary<JobState, JobState[]>
        {
            // Queued is the entry state. A job waiting for disk capacity has not started either, so
            // it can go back to Queued when the budget frees up.
            [JobState.Queued] = [JobState.WaitingForCapacity, JobState.Running, JobState.Cancelled, JobState.Expired],

            [JobState.WaitingForCapacity] = [JobState.Queued, JobState.Running, JobState.Cancelled, JobState.Expired],

            // Running is the only state a transfer writes bytes in, so it is the only one that can
            // become Ready, Paused, Done, Failed or Abandoned.
            [JobState.Running] =
            [
                JobState.Ready,
                JobState.Paused,
                JobState.Done,
                JobState.Failed,
                JobState.Cancelled,
                JobState.Abandoned,
                JobState.Expired,
            ],

            // A paused item resumes into Running, and a pause that outlives the ceiling expires.
            [JobState.Paused] = [JobState.Running, JobState.Cancelled, JobState.Expired, JobState.Abandoned],

            // Ready means "the file is on disk waiting for the archive": the archive writes it and
            // the job is Done, or the ceiling deletes it and the job is Expired.
            [JobState.Ready] = [JobState.Done, JobState.Cancelled, JobState.Expired, JobState.Abandoned],

            [JobState.Done] = [],
            [JobState.Failed] = [],
            [JobState.Cancelled] = [],
            [JobState.Abandoned] = [],
            [JobState.Expired] = [],
        };

    /// <summary>The states a job can never leave, which are the states every deletion ends in.</summary>
    public static IReadOnlySet<JobState> TerminalStates { get; } = new HashSet<JobState>
    {
        JobState.Done,
        JobState.Failed,
        JobState.Cancelled,
        JobState.Abandoned,
        JobState.Expired,
    };

    /// <summary>True when <paramref name="from"/> may become <paramref name="to"/>.</summary>
    public static bool CanTransition(JobState from, JobState to) =>
        Allowed.TryGetValue(from, out var next) && Array.IndexOf(next, to) >= 0;

    /// <summary>True when the job is finished and no further state change is possible.</summary>
    public static bool IsTerminal(JobState state) => TerminalStates.Contains(state);

    /// <summary>The states a job may move to from where it is, for a caller that needs the list.</summary>
    public static IReadOnlyList<JobState> Next(JobState from) =>
        Allowed.TryGetValue(from, out var next) ? next : [];
}
