using System.Globalization;
using System.Text.Json.Nodes;

namespace AdVideoSearch.Infrastructure.Sources.Google;

/// <summary>What a keyword resolves to on Google, and the reason when it resolves to nothing.</summary>
public sealed record GoogleSuggestions(
    IReadOnlyList<GoogleAdvertiserSuggestion> Advertisers,
    IReadOnlyList<string> Domains)
{
    public static GoogleSuggestions Empty { get; } = new([], []);
}

/// <summary>One advertiser the suggestion RPC matched.</summary>
public sealed record GoogleAdvertiserSuggestion(string Id, string Name, string? CountryCode);

/// <summary>
/// Reads the suggestion RPC's answer. This is the measured route from a keyword to creatives: the
/// creatives RPC has no working text search, so a keyword becomes the advertiser ids (or the
/// domain) the platform itself suggests.
/// </summary>
public static class GoogleSuggestionsParser
{
    public static GoogleSuggestions Parse(string body)
    {
        ArgumentNullException.ThrowIfNull(body);

        var root = GoogleCreativeParser.ParseRoot(body);

        var advertisers = new List<GoogleAdvertiserSuggestion>();
        var domains = new List<string>();

        if (root[GoogleFieldMap.SuggestionsResponse.Suggestion.ToString(CultureInfo.InvariantCulture)] is JsonArray suggestions)
        {
            foreach (var node in suggestions)
            {
                if (node is not JsonObject entry)
                {
                    continue;
                }

                var advertiser = Read(entry, GoogleFieldMap.SuggestionsResponse.AdvertiserSuggestion);
                if (advertiser is not null)
                {
                    var id = Text(advertiser, GoogleFieldMap.AdvertiserSuggestion.Id);
                    var name = Text(advertiser, GoogleFieldMap.AdvertiserSuggestion.Name);

                    if (!string.IsNullOrEmpty(id))
                    {
                        advertisers.Add(new GoogleAdvertiserSuggestion(
                            id,
                            name ?? string.Empty,
                            Text(advertiser, GoogleFieldMap.AdvertiserSuggestion.GeoCode)));
                    }
                }

                var domain = Read(entry, GoogleFieldMap.SuggestionsResponse.DomainSuggestion);
                var domainName = domain is null ? null : Text(domain, GoogleFieldMap.DomainSuggestion.Domain);
                if (!string.IsNullOrEmpty(domainName))
                {
                    domains.Add(domainName);
                }
            }
        }

        return new GoogleSuggestions(advertisers, domains);
    }

    private static JsonObject? Read(JsonObject entry, int field) =>
        entry[field.ToString(CultureInfo.InvariantCulture)] as JsonObject;

    private static string? Text(JsonObject node, int field) =>
        node[field.ToString(CultureInfo.InvariantCulture)] is JsonValue value
        && value.TryGetValue<string>(out var text)
            ? text
            : null;
}
