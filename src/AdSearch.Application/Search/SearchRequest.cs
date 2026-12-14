using AdSearch.Domain.Ads;
using AdSearch.Domain.Sources;
using AdSearch.Domain;

namespace AdSearch.Application.Search;

/// <summary>One search as the pipeline receives it, after validation (design 6).</summary>
public sealed record SearchRequest(
    Keyword Keyword,
    CountryCode Country,
    DateRange DateRange,
    int ResultsPerSource,
    bool VideoOnly,
    IReadOnlyList<SourceId> Sources);
