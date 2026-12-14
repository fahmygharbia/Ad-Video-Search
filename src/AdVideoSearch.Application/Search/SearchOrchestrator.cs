using AdVideoSearch.Domain.Sources;
using System.Diagnostics;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Application.Search;

/// <summary>
/// Step five of the pipeline (design 6): fan out to the eligible adapters in parallel, one linked
/// token source and one deadline per source, so one source failing, timing out or being throttled
/// never cancels another.
/// </summary>
public sealed class SearchOrchestrator
{
    private readonly SourceRegistry _registry;
    private readonly CacheCoordinator _cache;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _perSourceTimeout;

    public SearchOrchestrator(
        SourceRegistry registry,
        CacheCoordinator cache,
        TimeProvider clock,
        TimeSpan perSourceTimeout)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _perSourceTimeout = perSourceTimeout;
    }

    public async Task<SearchOutcome> SearchAsync(SearchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var key = SearchCacheKey.For(request);

        return await _cache
            .GetOrAddAsync(key, token => RunAsync(request, token), ct)
            .ConfigureAwait(false);
    }

    private async Task<SearchOutcome> RunAsync(SearchRequest request, CancellationToken ct)
    {
        var selection = _registry.Select(request);
        var searchId = Guid.NewGuid();

        var runs = selection.Eligible
            .Select(adapter => RunSourceAsync(adapter, request, ct))
            .ToArray();

        var results = await Task.WhenAll(runs).ConfigureAwait(false);

        var cards = new List<AdCard>();
        var sources = new Dictionary<SourceId, SourceOutcome>();

        foreach (var source in selection.Dropped)
        {
            sources[source.Key] = new SourceOutcome(
                SourceState.NotSupported,
                Returned: 0,
                TotalAvailable: null,
                Fault: AdapterFault.NotSupported,
                Elapsed: TimeSpan.Zero,
                Reason: source.Value);
        }

        foreach (var result in results)
        {
            sources[result.Source] = result.Outcome;
            cards.AddRange(result.Cards);
        }

        var merged = MergeService.Merge(cards);

        return new SearchOutcome(
            searchId,
            merged,
            sources,
            merged.Count,
            _clock.GetUtcNow());
    }

    private async Task<SourceRun> RunSourceAsync(
        IAdSourceAdapter adapter,
        SearchRequest request,
        CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        var cards = new List<AdCard>();
        var total = default(int?);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_perSourceTimeout);

        var query = new AdQuery(
            request.Keyword,
            request.Country,
            request.DateRange,
            request.ResultsPerSource,
            request.VideoOnly);

        SourceOutcome outcome;

        try
        {
            await foreach (var page in adapter
                .SearchAsync(query, deadline.Token)
                .WithCancellation(deadline.Token)
                .ConfigureAwait(false))
            {
                cards.AddRange(page.Cards);
                total ??= page.TotalAvailable;

                if (cards.Count >= request.ResultsPerSource)
                {
                    break;
                }
            }

            outcome = new SourceOutcome(
                SourceState.Ok,
                cards.Count,
                total,
                Fault: null,
                Stopwatch.GetElapsedTime(started));
        }
        catch (AdapterFaultException fault)
        {
            outcome = new SourceOutcome(
                StateFor(fault.Fault, cards.Count),
                cards.Count,
                total,
                fault.Fault,
                Stopwatch.GetElapsedTime(started),
                fault.Message);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            outcome = new SourceOutcome(
                SourceState.Partial,
                cards.Count,
                total,
                AdapterFault.Timeout,
                Stopwatch.GetElapsedTime(started),
                $"{adapter.Capabilities.DisplayName} did not finish inside {_perSourceTimeout.TotalSeconds:0} seconds.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            outcome = new SourceOutcome(
                SourceState.Failed,
                cards.Count,
                total,
                AdapterFault.Upstream,
                Stopwatch.GetElapsedTime(started),
                error.Message);
        }

        if (!adapter.Capabilities.SupportsDateRangePush && cards.Count > 0)
        {
            cards = [.. MergeService.WithinWindow(cards, request.DateRange)];

            // The chip reports the window the grid actually shows, so a source that returned four
            // records and kept three does not read as four cards (design 6, "Counts").
            outcome = outcome with { Returned = cards.Count };
        }

        return new SourceRun(adapter.Source, cards, outcome);
    }

    private static SourceState StateFor(AdapterFault fault, int cards) => fault switch
    {
        AdapterFault.Throttled => SourceState.Throttled,
        AdapterFault.Blocked => SourceState.Blocked,
        AdapterFault.Changed => SourceState.Changed,
        AdapterFault.Timeout => SourceState.Partial,
        AdapterFault.NotSupported => SourceState.NotSupported,
        _ => cards > 0 ? SourceState.Partial : SourceState.Failed,
    };

    private sealed record SourceRun(SourceId Source, IReadOnlyList<AdCard> Cards, SourceOutcome Outcome);
}
