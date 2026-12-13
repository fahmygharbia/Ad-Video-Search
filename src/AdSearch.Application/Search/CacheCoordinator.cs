using System.Collections.Concurrent;

namespace AdSearch.Application.Search;

/// <summary>
/// Step four of the pipeline (design 6): a cache hit streams the stored window, a miss takes the
/// single-flight handle so ten identical searches in one instance make one upstream run.
/// </summary>
public sealed class CacheCoordinator
{
    private readonly ISearchCache _cache;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _ttl;
    private readonly ConcurrentDictionary<string, Lazy<Task<SearchOutcome>>> _inFlight = new(StringComparer.Ordinal);

    public CacheCoordinator(ISearchCache cache, TimeProvider clock, TimeSpan ttl)
    {
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _ttl = ttl;
    }

    /// <summary>How many identical searches were collapsed onto one upstream run.</summary>
    public int CollapsedRequests { get; private set; }

    public async Task<SearchOutcome> GetOrAddAsync(
        string key,
        Func<CancellationToken, Task<SearchOutcome>> run,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(run);

        if (_cache.TryGet(key, out var cached) && cached is not null)
        {
            return cached;
        }

        var lazy = _inFlight.GetOrAdd(
            key,
            _ => new Lazy<Task<SearchOutcome>>(                async () =>
                {
                    try
                    {
                        var outcome = await run(ct).ConfigureAwait(false);
                        _cache.Set(key, outcome, _ttl);

                        return outcome;
                    }
                    finally
                    {
                        _inFlight.TryRemove(key, out var _);
                    }
                },
                LazyThreadSafetyMode.ExecutionAndPublication));

        if (lazy.IsValueCreated)
        {
            CollapsedRequests++;
        }

        return await lazy.Value.ConfigureAwait(false);
    }

    /// <summary>The current time from the pipeline's clock, so a cached entry's age is testable.</summary>
    public DateTimeOffset Now => _clock.GetUtcNow();
}
