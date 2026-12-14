using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Application.Search;

/// <summary>Which sources run, and which were dropped before the fan-out with their reason.</summary>
public sealed record SourceSelection(
    IReadOnlyList<IAdSourceAdapter> Eligible,
    IReadOnlyDictionary<SourceId, string> Dropped);

/// <summary>
/// Step three of the pipeline (design 6): the registry knows every adapter and its declared
/// capabilities, so a source that cannot serve the country is dropped before any upstream work,
/// with the sentence its chip shows.
/// </summary>
public sealed class SourceRegistry
{
    private readonly Dictionary<SourceId, IAdSourceAdapter> _adapters;

    public SourceRegistry(IEnumerable<IAdSourceAdapter> adapters)
    {
        ArgumentNullException.ThrowIfNull(adapters);

        _adapters = adapters
            .GroupBy(adapter => adapter.Source)
            .ToDictionary(group => group.Key, group => group.First());

        if (_adapters.Count == 0)
        {
            throw new ArgumentException("The registry needs at least one adapter.", nameof(adapters));
        }
    }

    public IReadOnlyCollection<IAdSourceAdapter> All => _adapters.Values;

    public SourceCapabilities Capabilities(SourceId source) => _adapters[source].Capabilities;

    public IReadOnlyList<SourceCapabilities> Capabilities() =>
        _adapters.Values.Select(adapter => adapter.Capabilities).ToArray();

    public SourceSelection Select(SearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var eligible = new List<IAdSourceAdapter>();
        var dropped = new Dictionary<SourceId, string>();

        foreach (var source in request.Sources)
        {
            if (!_adapters.TryGetValue(source, out var adapter))
            {
                dropped[source] = $"{source} is not connected.";
                continue;
            }

            if (!adapter.Capabilities.Countries.Contains(request.Country))
            {
                dropped[source] =
                    $"{adapter.Capabilities.DisplayName} does not cover {request.Country}.";
                continue;
            }

            eligible.Add(adapter);
        }

        return new SourceSelection(eligible, dropped);
    }
}
