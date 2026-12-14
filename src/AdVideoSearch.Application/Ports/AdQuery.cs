using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Ports;

/// <summary>
/// One search request as an adapter receives it. <see cref="PageToken"/> is the source's own
/// next-page token: null on the first call, and always null for a source that does not paginate
/// (design 5.1: Meta never paginates).
/// </summary>
public sealed record AdQuery(
    Keyword Keyword,
    CountryCode Country,
    DateRange DateRange,
    int ResultsPerSource,
    bool VideoOnly,
    string? PageToken = null);
