using System.Collections.Concurrent;

namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>What the pool is doing, for the host's health endpoint and for the tests.</summary>
public sealed record BrowserPoolSnapshot(
    int SessionsLive,
    int SessionsRetired,
    int SearchesServed,
    int Waits,
    int ProcessGeneration,
    bool Draining);

/// <summary>
/// The pool of browser sessions (design 5.2): two slots in v1, a session retired after 20 searches
/// or 10 minutes, the process retired after 100 searches or 90 minutes, and a queue rather than a
/// third browser when both slots are busy.
/// </summary>
/// <remarks>
/// Retirement happens between searches, never mid-search: a slot's session is only ever replaced
/// while the slot is checked out by the pool, before a fetch starts.
/// </remarks>
public sealed class BrowserPool : IBrowserSessionPool, IAsyncDisposable
{
    private readonly IBrowserProcessFactory _factory;
    private readonly BrowserOptions _options;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _freeSlots;
    private readonly ConcurrentQueue<int> _available;
    private readonly SlotState[] _slots;
    private readonly SemaphoreSlim _processGate = new(1, 1);
    private readonly Lock _state = new();

    private IBrowserProcess? _process;
    private int _processGeneration;
    private int _sessionsRetired;
    private int _searchesServed;
    private int _waits;
    private bool _draining;
    private bool _disposed;

    public BrowserPool(IBrowserProcessFactory factory, BrowserOptions options, TimeProvider clock)
    {
        _factory = factory ?? throw new ArgumentNullException(nameof(factory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));

        _options.Validate();

        _freeSlots = new SemaphoreSlim(_options.PoolSize, _options.PoolSize);
        _available = new ConcurrentQueue<int>(Enumerable.Range(0, _options.PoolSize));
        _slots = new SlotState[_options.PoolSize];

        for (var index = 0; index < _slots.Length; index++)
        {
            _slots[index] = new SlotState();
        }
    }

    /// <summary>
    /// Leases one session, waiting at most the configured lease window (design 5.1, step 1). When
    /// the window passes the caller gets <see cref="BrowserFault.Busy"/> and no third browser is
    /// opened.
    /// </summary>
    public async Task<IBrowserSessionLease> AcquireAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (Volatile.Read(ref _draining))
        {
            throw new BrowserFaultException(BrowserFault.ShutDown, "The browser host is shutting down and takes no new sessions.");
        }

        var acquired = await _freeSlots.WaitAsync(_options.LeaseTimeout, ct).ConfigureAwait(false);

        if (!acquired)
        {
            Interlocked.Increment(ref _waits);

            throw new BrowserFaultException(
                BrowserFault.Busy,
                $"Both browser sessions were busy for more than {_options.LeaseTimeoutSeconds} seconds.");
        }

        if (!_available.TryDequeue(out var slot))
        {
            _freeSlots.Release();

            throw new InvalidOperationException("The pool released a slot it never took.");
        }

        try
        {
            var session = await EnsureSessionAsync(slot, ct).ConfigureAwait(false);

            return new Lease(this, slot, session);
        }
        catch
        {
            _available.Enqueue(slot);
            _freeSlots.Release();

            throw;
        }
    }

    public BrowserPoolSnapshot Snapshot()
    {
        lock (_state)
        {
            return new BrowserPoolSnapshot(
                _slots.Count(slot => slot.Session is { IsUsable: true }),
                Volatile.Read(ref _sessionsRetired),
                Volatile.Read(ref _searchesServed),
                Volatile.Read(ref _waits),
                Volatile.Read(ref _processGeneration),
                Volatile.Read(ref _draining));
        }
    }

    /// <summary>
    /// Stops taking new sessions and lets the searches in flight finish (design 5.2: the watchdog
    /// "stops accepting new sessions, finishes the current search, and exits").
    /// </summary>
    public void BeginDrain() => Volatile.Write(ref _draining, true);

    /// <summary>Waits until every leased session has come back, or the grace period passes.</summary>
    public async Task<bool> WaitForIdleAsync(TimeSpan grace, CancellationToken ct)
    {
        var deadline = _clock.GetUtcNow() + grace;

        while (_clock.GetUtcNow() < deadline)
        {
            if (_freeSlots.CurrentCount == _options.PoolSize)
            {
                return true;
            }

            await Task.Delay(50, ct).ConfigureAwait(false);
        }

        return _freeSlots.CurrentCount == _options.PoolSize;
    }

    /// <summary>Closes every session and the process, so the host exits with nothing running.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Volatile.Write(ref _draining, true);

        IBrowserProcess? process;

        await _processGate.WaitAsync().ConfigureAwait(false);
        try
        {
            process = _process;
            _process = null;
        }
        finally
        {
            _processGate.Release();
        }

        await RetireSessionsAsync().ConfigureAwait(false);

        if (process is not null)
        {
            await process.DisposeAsync().ConfigureAwait(false);
        }

        _processGate.Dispose();
        _freeSlots.Dispose();
    }

    private async Task<IBrowserSession> EnsureSessionAsync(int index, CancellationToken ct)
    {
        var process = await EnsureProcessAsync(ct).ConfigureAwait(false);

        IBrowserSession? current;
        DateTimeOffset created;

        lock (_state)
        {
            current = _slots[index].Session;
            created = _slots[index].CreatedAt;
        }

        if (current is { IsUsable: true } && !ShouldRetireSession(current, created))
        {
            return current;
        }

        if (current is not null)
        {
            await RetireSessionAsync(index).ConfigureAwait(false);
        }

        var session = await process.CreateSessionAsync(ct).ConfigureAwait(false);

        lock (_state)
        {
            _slots[index].Session = session;
            _slots[index].CreatedAt = _clock.GetUtcNow();
        }

        return session;
    }

    private async Task<IBrowserProcess> EnsureProcessAsync(CancellationToken ct)
    {
        await _processGate.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            var current = Volatile.Read(ref _process);

            if (current is { IsClosed: false } && !ShouldRetireProcess(current))
            {
                return current;
            }

            if (current is not null)
            {
                await RetireSessionsAsync().ConfigureAwait(false);
                await current.DisposeAsync().ConfigureAwait(false);
            }

            var launched = await _factory.LaunchAsync(ct).ConfigureAwait(false);

            Volatile.Write(ref _process, launched);
            Interlocked.Increment(ref _processGeneration);

            return launched;
        }
        finally
        {
            _processGate.Release();
        }
    }

    private bool ShouldRetireSession(IBrowserSession session, DateTimeOffset createdAt) =>
        session.SearchesUsed >= _options.SessionMaxSearches
        || _clock.GetUtcNow() - createdAt >= _options.SessionMaxAge;

    private bool ShouldRetireProcess(IBrowserProcess process) =>
        process.SearchesServed >= _options.ProcessMaxSearches
        || _clock.GetUtcNow() - process.StartedAt >= _options.ProcessMaxAge;

    private async Task RetireSessionAsync(int index)
    {
        IBrowserSession? session;

        lock (_state)
        {
            session = _slots[index].Session;
            _slots[index].Session = null;
        }

        if (session is null)
        {
            return;
        }

        Interlocked.Increment(ref _sessionsRetired);

        await DisposeSessionAsync(session).ConfigureAwait(false);
    }

    private async Task RetireSessionsAsync()
    {
        for (var index = 0; index < _slots.Length; index++)
        {
            await RetireSessionAsync(index).ConfigureAwait(false);
        }
    }

    private static async Task DisposeSessionAsync(IBrowserSession session)
    {
        if (session is IAsyncDisposable disposable)
        {
            await disposable.DisposeAsync().ConfigureAwait(false);
        }
    }

    private void Release(int index)
    {
        _available.Enqueue(index);
        _freeSlots.Release();
    }

    private sealed class SlotState
    {
        internal IBrowserSession? Session { get; set; }

        internal DateTimeOffset CreatedAt { get; set; }
    }

    private sealed class Lease : IBrowserSessionLease
    {
        private readonly BrowserPool _pool;
        private readonly int _slot;
        private int _released;

        internal Lease(BrowserPool pool, int slot, IBrowserSession session)
        {
            _pool = pool;
            _slot = slot;
            Session = session;
        }

        public IBrowserSession Session { get; }

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                Interlocked.Increment(ref _pool._searchesServed);
                _pool.Release(_slot);
            }

            return ValueTask.CompletedTask;
        }
    }
}
