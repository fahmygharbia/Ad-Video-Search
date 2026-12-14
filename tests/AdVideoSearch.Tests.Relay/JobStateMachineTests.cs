using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Tests.Relay;

/// <summary>
/// The job state machine (design 8.4). These are the rules the relay's single funnel asks, so they
/// are asserted directly rather than inferred from a transfer.
/// </summary>
public sealed class JobStateMachineTests
{
    /// <summary>Every state a deletion leaves behind, which is every state Done must never follow.</summary>
    public static TheoryData<JobState> States_a_deletion_leaves_behind => new()
    {
        JobState.Expired,
        JobState.Cancelled,
        JobState.Abandoned,
        JobState.Failed,
        JobState.Done,
    };

    [Theory]
    [MemberData(nameof(States_a_deletion_leaves_behind))]
    public void No_state_after_a_deletion_can_become_done(JobState terminal)
    {
        Assert.True(JobStateMachine.IsTerminal(terminal));
        Assert.False(JobStateMachine.CanTransition(terminal, JobState.Done));

        foreach (var next in Enum.GetValues<JobState>())
        {
            Assert.False(
                JobStateMachine.CanTransition(terminal, next),
                $"{terminal} must not move to {next}");
        }
    }

    [Theory]
    [InlineData(JobState.Queued, JobState.Running)]
    [InlineData(JobState.Queued, JobState.WaitingForCapacity)]
    [InlineData(JobState.WaitingForCapacity, JobState.Running)]
    [InlineData(JobState.Running, JobState.Ready)]
    [InlineData(JobState.Running, JobState.Done)]
    [InlineData(JobState.Running, JobState.Paused)]
    [InlineData(JobState.Paused, JobState.Running)]
    [InlineData(JobState.Ready, JobState.Done)]
    [InlineData(JobState.Ready, JobState.Expired)]
    [InlineData(JobState.Paused, JobState.Expired)]
    [InlineData(JobState.Running, JobState.Expired)]
    [InlineData(JobState.Running, JobState.Cancelled)]
    [InlineData(JobState.Paused, JobState.Cancelled)]
    [InlineData(JobState.Running, JobState.Abandoned)]
    [InlineData(JobState.Running, JobState.Failed)]
    public void The_documented_transitions_are_allowed(JobState from, JobState to) =>
        Assert.True(JobStateMachine.CanTransition(from, to), $"{from} -> {to} must be allowed");

    [Theory]
    [InlineData(JobState.Queued, JobState.Done)]
    [InlineData(JobState.Queued, JobState.Ready)]
    [InlineData(JobState.Queued, JobState.Paused)]
    [InlineData(JobState.WaitingForCapacity, JobState.Done)]
    [InlineData(JobState.Ready, JobState.Running)]
    [InlineData(JobState.Ready, JobState.Paused)]
    [InlineData(JobState.Done, JobState.Expired)]
    [InlineData(JobState.Cancelled, JobState.Running)]
    [InlineData(JobState.Expired, JobState.Paused)]
    [InlineData(JobState.Abandoned, JobState.Done)]
    public void Everything_else_is_refused(JobState from, JobState to) =>
        Assert.False(JobStateMachine.CanTransition(from, to), $"{from} -> {to} must be refused");

    [Fact]
    public void Done_is_only_reachable_from_a_running_or_ready_job()
    {
        var from = Enum.GetValues<JobState>()
            .Where(state => JobStateMachine.CanTransition(state, JobState.Done))
            .OrderBy(state => state)
            .ToArray();

        Assert.Equal([JobState.Running, JobState.Ready], from);
    }

    [Fact]
    public void Every_state_is_named_by_the_machine()
    {
        // A member added to JobState without a rule would otherwise sit at "nothing may follow it",
        // which is how a state machine silently rots.
        foreach (var state in Enum.GetValues<JobState>())
        {
            Assert.Equal(JobStateMachine.IsTerminal(state), JobStateMachine.Next(state).Count == 0);
        }
    }
}
