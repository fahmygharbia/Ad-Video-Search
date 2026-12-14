namespace AdVideoSearch.Domain.Sources;

/// <summary>
/// The state of one source inside one search (design 6, "Partial results").
/// A source that returned nothing is never rendered as "no results": Failed carries a reason.
/// </summary>
public enum SourceState
{
    Ok = 1,
    Partial = 2,
    Throttled = 3,
    Blocked = 4,
    Changed = 5,
    NotSupported = 6,
    Failed = 7,
}
