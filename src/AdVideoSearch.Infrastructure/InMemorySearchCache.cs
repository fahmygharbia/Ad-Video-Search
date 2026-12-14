using AdVideoSearch.Application.Search;

namespace AdVideoSearch.Infrastructure;

/// <summary>
/// The in-process search cache M1 ships, with the 600 second TTL from design 7.1. The Redis
/// implementation replaces it in M4 behind the same interface.
/// </summary>
public sealed class InMemorySearchCache : ISearchCache
{
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;

    public InMemorySearchCache(TimeProvider clock) =>
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));

    public bool TryGet(string key, out SearchOutcome? outcome)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry) && entry.ExpiresAt > _clock.GetUtcNow())
            {
                outcome = entry.Outcome;

                return true;
            }

            _entries.Remove(key);
            outcome = null;

            return false;
        }
    }

    public void Set(string key, SearchOutcome outcome, TimeSpan ttl)
    {
        lock (_gate)
        {
            _entries[key] = new Entry(outcome, _clock.GetUtcNow() + ttl);
        }
    }

    private sealed record Entry(SearchOutcome Outcome, DateTimeOffset ExpiresAt);
}
