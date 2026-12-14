namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// The sessions the host has handed out, by id, so a client can fetch several documents on one
/// session and give it back when it is done. An idle lease is taken back, so a client that died
/// cannot hold a slot forever.
/// </summary>
public sealed class BrowserSessionRegistry : IAsyncDisposable
{
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private bool _disposed;

    public BrowserSessionRegistry(TimeProvider clock) =>
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>Takes a lease under a new id and returns it.</summary>
    public string Add(IBrowserSessionLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);

        var id = Guid.NewGuid().ToString("N");
        var now = _clock.GetUtcNow();

        lock (_gate)
        {
            _entries[id] = new Entry(lease, now);
        }

        return id;
    }

    /// <summary>The leased session, or null when the id is unknown or already released.</summary>
    public IBrowserSession? Find(string sessionId)
    {
        ArgumentNullException.ThrowIfNull(sessionId);

        lock (_gate)
        {
            if (!_entries.TryGetValue(sessionId, out var entry))
            {
                return null;
            }

            entry.LastUsed = _clock.GetUtcNow();

            return entry.Lease.Session;
        }
    }

    /// <summary>Gives one session back to the pool. False when the id was never leased.</summary>
    public async Task<bool> ReleaseAsync(string sessionId)
    {
        ArgumentNullException.ThrowIfNull(sessionId);

        IBrowserSessionLease? lease;

        lock (_gate)
        {
            if (!_entries.Remove(sessionId, out var entry))
            {
                return false;
            }

            lease = entry.Lease;
        }

        await lease.DisposeAsync().ConfigureAwait(false);

        return true;
    }

    /// <summary>Releases every lease that has not been used for the idle window. Returns how many.</summary>
    public async Task<int> SweepAsync(TimeSpan idle)
    {
        List<IBrowserSessionLease> expired = [];

        var cutoff = _clock.GetUtcNow() - idle;

        lock (_gate)
        {
            foreach (var (id, entry) in _entries.ToArray())
            {
                if (entry.LastUsed <= cutoff)
                {
                    expired.Add(entry.Lease);
                    _entries.Remove(id);
                }
            }
        }

        foreach (var lease in expired)
        {
            await lease.DisposeAsync().ConfigureAwait(false);
        }

        return expired.Count;
    }

    public async Task ReleaseAllAsync()
    {
        List<IBrowserSessionLease> leases;

        lock (_gate)
        {
            leases = [.. _entries.Values.Select(entry => entry.Lease)];
            _entries.Clear();
        }

        foreach (var lease in leases)
        {
            await lease.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        await ReleaseAllAsync().ConfigureAwait(false);
    }

    private sealed class Entry
    {
        internal Entry(IBrowserSessionLease lease, DateTimeOffset lastUsed)
        {
            Lease = lease;
            LastUsed = lastUsed;
        }

        internal IBrowserSessionLease Lease { get; }

        internal DateTimeOffset LastUsed { get; set; }
    }
}
