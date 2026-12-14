using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>One item of a batch: what to fetch, in which position, and what became of it.</summary>
public sealed class BatchItem
{
    internal BatchItem(
        int position,
        AdRef adRef,
        string label,
        string? adId,
        string advertiser,
        DateOnly? firstShown)
    {
        Position = position;
        AdRef = adRef;
        Label = label;
        AdId = adId;
        Advertiser = advertiser;
        FirstShown = firstShown;
    }

    /// <summary>One-based, and the number that leads the entry name (design 8.5).</summary>
    public int Position { get; }

    public AdRef AdRef { get; }

    /// <summary>What the queue row shows: the advertiser and a slice of the title.</summary>
    public string Label { get; }

    public string? AdId { get; }

    public string Advertiser { get; }

    public DateOnly? FirstShown { get; }

    /// <summary>The job once it has started; null before that and for a refused item.</summary>
    public DownloadJob? Job { get; internal set; }

    /// <summary>The sentence a source gave for having no file, which is not a failure (design 4.4).</summary>
    public string? Refusal { get; internal set; }

    /// <summary>The sentence for an item that failed for a reason the user can retry.</summary>
    public string? Failure { get; internal set; }

    /// <summary>The archive attempt that delivered it, so a retried archive can skip it.</summary>
    public int? DeliveredInAttempt { get; internal set; }

    /// <summary>True when a pause outlived the hour ceiling, so the resume began at zero.</summary>
    public bool RestartedFromZero { get; internal set; }

    public string? EntryName { get; internal set; }

    public long Bytes => Job?.BytesWritten ?? 0;

    public long? BytesExpected => Job?.BytesExpected;

    public bool IsDelivered => Job?.State is JobState.Done;

    /// <summary>Nothing more will happen to this item: it was refused, or its job is finished.</summary>
    public bool IsSettled =>
        Refusal is not null
        || Failure is not null
        || Job?.State is JobState.Done or JobState.Failed or JobState.Cancelled or JobState.Abandoned or JobState.Expired;
}

/// <summary>One batch request: the queue in the order the user selected it.</summary>
public sealed record BatchItemSpec(
    AdRef AdRef,
    string Label,
    string? AdId,
    string Advertiser,
    DateOnly? FirstShown);

/// <summary>
/// A batch download (design 8.5, M5): an ordered queue of items, the pause and resume the user can
/// press, and the place each item has reached. It holds no dependency on the relay's transfer, so
/// the queue's own rules are testable without a network.
/// </summary>
public sealed class BatchDownload
{
    private readonly Lock _gate = new();
    private readonly List<BatchItem> _items = [];
    private TaskCompletionSource _resumed = Completed();
    private CancellationTokenSource? _run;

    internal BatchDownload(Guid id, string userId, string name, DateTimeOffset createdAt)
    {
        Id = id;
        UserId = userId;
        Name = name;
        CreatedAt = createdAt;
        State = BatchState.Queued;
        PauseSignal = new BatchPauseSignal(this);
    }

    /// <summary>The signal a transfer reads between chunks, so a pause keeps the partial file.</summary>
    public IPauseSignal PauseSignal { get; }

    public Guid Id { get; }

    public string UserId { get; }

    public string Name { get; }

    public DateTimeOffset CreatedAt { get; }

    public BatchState State { get; private set; }

    /// <summary>How many archive attempts this batch has had; a retry continues it per entry.</summary>
    public int Attempt { get; private set; }

    public IReadOnlyList<BatchItem> Items
    {
        get
        {
            lock (_gate)
            {
                return _items.ToArray();
            }
        }
    }

    /// <summary>Items that never started, so cancelling can give their download allowance back.</summary>
    public int UnstartedCount => Items.Count(item => item.Job is null);

    public bool IsPaused => State is BatchState.Paused;

    public bool IsCancelled => State is BatchState.Cancelled;

    internal void Add(BatchItemSpec spec)
    {
        lock (_gate)
        {
            _items.Add(new BatchItem(
                _items.Count + 1,
                spec.AdRef,
                spec.Label,
                spec.AdId,
                spec.Advertiser,
                spec.FirstShown));
        }
    }

    /// <summary>Moves the batch, refusing a transition the batch state machine forbids.</summary>
    internal bool TrySetState(BatchState next)
    {
        lock (_gate)
        {
            if (!BatchStateMachine.CanTransition(State, next))
            {
                return false;
            }

            State = next;

            return true;
        }
    }

    /// <summary>
    /// Pauses the batch. Every item keeps its place and its partial file: nothing is deleted here,
    /// which is why a paused batch still holds a temporary file and the hour ceiling still applies.
    /// </summary>
    public bool Pause()
    {
        TaskCompletionSource? parked = null;

        lock (_gate)
        {
            if (!BatchStateMachine.CanTransition(State, BatchState.Paused) || State is BatchState.Paused)
            {
                return false;
            }

            State = BatchState.Paused;
            parked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _resumed = parked;
        }

        return parked is not null;
    }

    /// <summary>Resumes the batch where it stopped: the same item, from its own byte count.</summary>
    public bool Resume()
    {
        TaskCompletionSource toRelease;

        lock (_gate)
        {
            if (State is not BatchState.Paused)
            {
                return false;
            }

            State = BatchState.Running;
            toRelease = _resumed;
        }

        toRelease.TrySetResult();

        return true;
    }

    /// <summary>Cancel is a deletion trigger: the run stops and the in-flight file goes (design 8.4).</summary>
    public bool Cancel()
    {
        TaskCompletionSource toRelease;
        CancellationTokenSource? run;

        lock (_gate)
        {
            if (BatchStateMachine.IsTerminal(State))
            {
                return false;
            }

            State = BatchState.Cancelled;
            toRelease = _resumed;
            run = _run;
        }

        toRelease.TrySetResult();

        if (run is not null)
        {
            run.Cancel();
        }

        return true;
    }

    /// <summary>Blocks the run while the batch is paused, and returns as soon as it is resumed.</summary>
    public Task WaitWhilePausedAsync(CancellationToken ct)
    {
        Task gate;

        lock (_gate)
        {
            if (State is not BatchState.Paused)
            {
                return Task.CompletedTask;
            }

            gate = _resumed.Task;
        }

        return gate.WaitAsync(ct);
    }

    internal CancellationTokenSource BeginRun(CancellationToken ct)
    {
        lock (_gate)
        {
            Attempt++;
            _run = CancellationTokenSource.CreateLinkedTokenSource(ct);

            // A paused batch stays paused: the archive request parks at its first item instead of
            // quietly resuming a queue the user stopped.
            if (State is not BatchState.Paused)
            {
                State = BatchState.Running;
                _resumed.TrySetResult();
            }

            return _run;
        }
    }

    /// <summary>True while an archive request is driving this batch.</summary>
    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _run is not null;
            }
        }
    }

    internal void EndRun()
    {
        lock (_gate)
        {
            _run?.Dispose();
            _run = null;
        }
    }

    /// <summary>
    /// The batch is over: Completed when anything was delivered, Failed when nothing could be. A
    /// cancelled batch stays cancelled.
    /// </summary>
    internal BatchState Complete()
    {
        lock (_gate)
        {
            if (State is BatchState.Cancelled)
            {
                return State;
            }

            var items = _items.ToArray();
            var delivered = items.Any(item => item.IsDelivered);
            var pending = items.Any(item => !item.IsSettled);

            var next = pending
                ? State
                : delivered
                    ? BatchState.Completed
                    : BatchState.Failed;

            if (next != State && BatchStateMachine.CanTransition(State, next))
            {
                State = next;
            }

            return State;
        }
    }

    /// <summary>The batch, seen by a transfer as one question: are we paused?</summary>
    private sealed class BatchPauseSignal : IPauseSignal
    {
        private readonly BatchDownload _batch;

        public BatchPauseSignal(BatchDownload batch) => _batch = batch;

        public bool IsPaused => _batch.IsPaused;
    }

    private static TaskCompletionSource Completed()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult();

        return source;
    }
}
