using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Ports;

/// <summary>
/// What a source can do, declared as data (design 4.3). The API returns this verbatim, the UI
/// renders from it, and the contract test suite holds the adapter to it.
/// </summary>
public sealed record SourceCapabilities
{
    public SourceCapabilities(
        SourceId source,
        SourceSurface surface,
        string displayName,
        bool supportsKeyword,
        bool supportsCountry,
        bool supportsDateRangePush,
        bool supportsPaging,
        int maxRecordsPerFetch,
        IReadOnlyDictionary<AdField, FieldAvailability> fields,
        MediaAvailability media,
        SourceRateProfile rate,
        IReadOnlyList<CountryCode>? countries = null)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(rate);

        if (string.IsNullOrWhiteSpace(displayName))
        {
            throw new ArgumentException("A source needs a display name.", nameof(displayName));
        }

        if (maxRecordsPerFetch <= 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxRecordsPerFetch), maxRecordsPerFetch, "A source must return at least one record per fetch.");
        }

        Source = source;
        Surface = surface;
        DisplayName = displayName;
        SupportsKeyword = supportsKeyword;
        SupportsCountry = supportsCountry;
        SupportsDateRangePush = supportsDateRangePush;
        SupportsPaging = supportsPaging;
        MaxRecordsPerFetch = maxRecordsPerFetch;
        Fields = fields;
        Media = media;
        Rate = rate;
        Countries = countries ?? Enum.GetValues<CountryCode>();
    }

    public SourceId Source { get; }

    public SourceSurface Surface { get; }

    public string DisplayName { get; }

    public bool SupportsKeyword { get; }

    public bool SupportsCountry { get; }

    public bool SupportsDateRangePush { get; }

    public bool SupportsPaging { get; }

    public int MaxRecordsPerFetch { get; }

    public IReadOnlyDictionary<AdField, FieldAvailability> Fields { get; }

    public MediaAvailability Media { get; }

    /// <summary>
    /// The countries this source covers. Design 4.3 has a boolean <c>SupportsCountry</c> and no
    /// list, while its own TikTok row says "Saudi Arabia and UAE only"; the chip needs the list to
    /// grey out before the search runs, so the capability carries it.
    /// </summary>
    public IReadOnlyList<CountryCode> Countries { get; }

    public SourceRateProfile Rate { get; }
}
