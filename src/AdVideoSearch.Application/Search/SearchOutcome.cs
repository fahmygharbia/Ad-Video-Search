using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Application.Search;

/// <summary>
/// What happened to one source inside one search (design 6, "Partial results"). A source that
/// returned nothing is never "no results": the state and the fault say why.
/// </summary>
public sealed record SourceOutcome(
    SourceState State,
    int Returned,
    int? TotalAvailable,
    AdapterFault? Fault,
    TimeSpan Elapsed,
    string? Reason = null);

/// <summary>
/// The orchestrator's return type is an outcome, not a list: it cannot express success without
/// saying what happened to each source (design 6).
/// </summary>
public sealed record SearchOutcome(
    Guid SearchId,
    IReadOnlyList<AdCard> Cards,
    IReadOnlyDictionary<SourceId, SourceOutcome> Sources,
    int FetchedWindowSize,
    DateTimeOffset CompletedAt)
{
    /// <summary>A source is in the run when it is not reported as unsupported.</summary>
    public IEnumerable<SourceId> ContributingSources =>
        Sources.Where(pair => pair.Value.State != SourceState.NotSupported).Select(pair => pair.Key);
}
