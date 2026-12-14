using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Ports;

/// <summary>
/// One page of cards plus the source's own count for the query, which is what lets the UI say
/// "30 of 1,073" instead of "30" (design 4.1).
/// </summary>
public sealed record AdPage(
    SourceId Source,
    SourceSurface Surface,
    int PageIndex,
    IReadOnlyList<AdCard> Cards,
    int? TotalAvailable,
    bool HasMore);
