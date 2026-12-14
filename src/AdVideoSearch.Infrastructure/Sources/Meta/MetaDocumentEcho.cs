using System.Text.Json;

namespace AdVideoSearch.Infrastructure.Sources.Meta;

/// <summary>What the document says it was asked for.</summary>
public sealed record MetaDocumentEcho(string? Country, string? Query);

/// <summary>
/// Reads the country and query the document echoes back (design 5.1, step 7). The echo is the
/// guard that stops a silent fallback to the United States from looking like a successful search
/// (PRD 7.2). Pure.
/// </summary>
public static class MetaDocumentEchoParser
{
    public static MetaDocumentEcho? TryParse(string document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var needle = "\"" + MetaEndpoints.EchoKey + "\":";
        var from = 0;

        while (from < document.Length)
        {
            var at = document.IndexOf(needle, from, StringComparison.Ordinal);

            if (at < 0)
            {
                return null;
            }

            var start = at + needle.Length;

            while (start < document.Length && char.IsWhiteSpace(document[start]))
            {
                start++;
            }

            if (start < document.Length && document[start] == '{')
            {
                var end = MetaRelayJson.MatchObject(document, start);

                if (end > start)
                {
                    var echo = Read(document[start..(end + 1)]);

                    if (echo is not null)
                    {
                        return echo;
                    }
                }
            }

            from = at + needle.Length;
        }

        return null;
    }

    private static MetaDocumentEcho? Read(string json)
    {
        try
        {
            using var parsed = JsonDocument.Parse(json);
            var root = parsed.RootElement;

            var country = Text(root, "country");
            var query = Text(root, "query") ?? Text(root, "queryString");

            return country is null && query is null ? null : new MetaDocumentEcho(country, query);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.String
            ? value.GetString()
            : null;
}
