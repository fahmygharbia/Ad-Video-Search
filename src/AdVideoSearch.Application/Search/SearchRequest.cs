using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Search;

/// <summary>One search as the pipeline receives it, after validation (design 6).</summary>
public sealed record SearchRequest(
    Keyword Keyword,
    CountryCode Country,
    DateRange DateRange,
    int ResultsPerSource,
    bool VideoOnly,
    IReadOnlyList<SourceId> Sources);
