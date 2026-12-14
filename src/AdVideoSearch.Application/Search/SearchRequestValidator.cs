using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Search;

/// <summary>The raw shape a caller sends, before validation.</summary>
public sealed record SearchInput(
    string? Keyword,
    string? Country,
    DateOnly? From,
    DateOnly? To,
    int? ResultsPerSource,
    bool? VideoOnly,
    IReadOnlyList<SourceId>? Sources);

/// <summary>
/// One rejection, named by the field it belongs to and by a stable code. Never a silent coercion
/// (design 6, step 1), and never a sentence a client would have to translate out of English.
/// </summary>
public sealed record ValidationFailure(string Field, string Code, string Message);

/// <summary>Either a request or the reasons it was refused.</summary>
public sealed record ValidationResult(SearchRequest? Request, IReadOnlyList<ValidationFailure> Failures)
{
    public bool IsValid => Failures.Count == 0 && Request is not null;
}

/// <summary>
/// Step one of the pipeline (design 6): keyword 2 to 200 characters with no operators, a country
/// from the supported list, a date window inside today, 50 to 500 results per source, video-only
/// true unless asked otherwise.
/// </summary>
public static class SearchRequestValidator
{
    public const int MinimumResultsPerSource = 50;
    public const int MaximumResultsPerSource = 500;
    public const int DefaultResultsPerSource = 150;
    public const int DefaultWindowDays = 90;

    public static ValidationResult Validate(SearchInput input, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(input);

        var failures = new List<ValidationFailure>();

        Keyword? keyword = null;
        try
        {
            keyword = Keyword.Create(input.Keyword);
        }
        catch (ArgumentException error)
        {
            failures.Add(new ValidationFailure("keyword", "search.keyword.invalid", error.Message));
        }

        var country = ParseCountry(input.Country, failures);

        var to = input.To ?? today;
        var from = input.From ?? to.AddDays(-DefaultWindowDays);

        if (input.To is not null && input.To.Value > today)
        {
            failures.Add(new ValidationFailure("to", "search.to.future", "The end of the range cannot be in the future."));
        }

        if (from > to)
        {
            failures.Add(new ValidationFailure("from", "search.from.after_to", "The start of the range cannot be after its end."));
        }

        var results = input.ResultsPerSource ?? DefaultResultsPerSource;
        if (results is < MinimumResultsPerSource or > MaximumResultsPerSource)
        {
            failures.Add(new ValidationFailure(
                "resultsPerSource",
                "search.results_per_source.range",
                $"Results per source must be between {MinimumResultsPerSource} and {MaximumResultsPerSource}."));
        }

        var sources = input.Sources is { Count: > 0 }
            ? input.Sources.Distinct().ToArray()
            : [SourceId.Meta, SourceId.Google, SourceId.TikTok];

        if (failures.Count > 0 || keyword is null || country is null)
        {
            return new ValidationResult(null, failures);
        }

        return new ValidationResult(
            new SearchRequest(
                keyword,
                country.Value,
                new DateRange(from, to),
                results,
                input.VideoOnly ?? true,
                sources),
            []);
    }

    private static CountryCode? ParseCountry(string? country, List<ValidationFailure> failures)
    {
        if (string.IsNullOrWhiteSpace(country))
        {
            failures.Add(new ValidationFailure("country", "search.country.required", "A country is required."));
            return null;
        }

        if (Enum.TryParse<CountryCode>(country, ignoreCase: true, out var parsed))
        {
            return parsed;
        }

        failures.Add(new ValidationFailure("country", "search.country.unknown", $"'{country}' is not a country this product searches."));
        return null;
    }
}
