using AdVideoSearch.Domain.Ads;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Sources.Google;

/// <summary>
/// Turns a captured SearchCreatives response into records (design 5.3, step 3). The parser takes
/// a string and nothing else: no HTTP client, no clock, no disk, which is what makes it testable
/// against a fixture and impossible to blame for a network problem.
/// </summary>
public static class GoogleCreativeParser
{
    /// <summary>The share of expected records below which the page counts as changed.</summary>
    public const double MinimumYield = 0.30;

    /// <summary>
    /// Parses one page. A body that is not the JSON object the RPC returns (an HTML error page,
    /// for instance) raises <see cref="AdVideoSearch.Application.Ports.AdapterFault.Changed"/> rather
    /// than returning zero records as if the query had no matches.
    /// </summary>
    public static GoogleSearchPage ParsePage(string body, CountryCode country)
    {
        ArgumentNullException.ThrowIfNull(body);

        var root = ParseRoot(body);

        var creatives = new List<GoogleCreative>();
        var rawCount = 0;

        if (root[GoogleFieldMap.Response.Creative.ToString(CultureInfo.InvariantCulture)] is JsonArray array)
        {
            rawCount = array.Count;

            foreach (var node in array)
            {
                if (node is JsonObject record)
                {
                    var creative = ParseCreative(record, country);
                    if (creative is not null)
                    {
                        creatives.Add(creative);
                    }
                }
            }
        }

        return new GoogleSearchPage(
            creatives,
            ReadString(root, GoogleFieldMap.Response.NextPageToken),
            ReadTotal(root),
            rawCount);
    }

    /// <summary>The root object, or a Changed fault when the body is not one.</summary>
    public static JsonObject ParseRoot(string body)
    {
        ArgumentNullException.ThrowIfNull(body);

        var trimmed = body.TrimStart();

        if (trimmed.Length == 0 || trimmed[0] != '{')
        {
            throw new AdVideoSearch.Application.Ports.AdapterFaultException(
                AdVideoSearch.Application.Ports.AdapterFault.Changed,
                "The Google response was not the JSON object the RPC returns.");
        }

        try
        {
            return JsonNode.Parse(trimmed) as JsonObject
                ?? throw new AdVideoSearch.Application.Ports.AdapterFaultException(
                    AdVideoSearch.Application.Ports.AdapterFault.Changed,
                    "The Google response was not a JSON object.");
        }
        catch (JsonException error)
        {
            throw new AdVideoSearch.Application.Ports.AdapterFaultException(
                AdVideoSearch.Application.Ports.AdapterFault.Changed,
                "The Google response was not valid JSON.",
                error);
        }
    }

    private static GoogleCreative? ParseCreative(JsonObject record, CountryCode country)
    {
        var advertiserId = ReadString(record, GoogleFieldMap.Creative.AdvertiserId);
        var creativeId = ReadString(record, GoogleFieldMap.Creative.CreativeId);

        if (string.IsNullOrEmpty(advertiserId) || string.IsNullOrEmpty(creativeId))
        {
            return null;
        }

        var firstShown = ReadTimestamp(record, GoogleFieldMap.Creative.ActivityStart);
        var lastShown = ReadTimestamp(record, GoogleFieldMap.Creative.ActivityEnd);

        if (firstShown is null || lastShown is null)
        {
            return null;
        }

        var variation = record[GoogleFieldMap.Creative.RenderingVariation.ToString(CultureInfo.InvariantCulture)] as JsonObject;

        return new GoogleCreative(
            advertiserId,
            creativeId,
            ReadString(record, GoogleFieldMap.Creative.AdvertiserName),
            ReadString(record, GoogleFieldMap.Creative.MatchedDomain),
            ToMediaType(ReadInt(record, GoogleFieldMap.Creative.CreativeFormat)),
            firstShown.Value,
            lastShown.Value,
            ReadInt(record, GoogleFieldMap.Creative.NumServedDays) ?? 0,
            ReadBool(record, GoogleFieldMap.Creative.IsAdvertiserUnverified) ?? false,
            GoogleThumbnailExtractor.Extract(ReadNestedString(
                variation, GoogleFieldMap.RenderingVariation.ImageFragment, GoogleFieldMap.RenderingVariation.ImageFragmentHtml)),
            ReadNestedUri(variation, GoogleFieldMap.RenderingVariation.PreviewLoader, GoogleFieldMap.RenderingVariation.PreviewLoaderUrl),
            SourceUrl(advertiserId, creativeId, country));
    }

    /// <summary>The creative's page on the source, which every card must carry (design 4.2).</summary>
    public static Uri SourceUrl(string advertiserId, string creativeId, CountryCode country) =>
        new Uri(
            $"{GoogleEndpoints.BaseAddress.Scheme}://{GoogleEndpoints.BaseAddress.Host}" +
            string.Format(CultureInfo.InvariantCulture, GoogleEndpoints.CreativePathFormat, advertiserId, creativeId) +
            $"?{GoogleEndpoints.RegionQueryKey}={GoogleEndpoints.RegionCode(country)}");

    /// <summary>The creativeFormat enum to the contract's media type.</summary>
    public static MediaType ToMediaType(int? format) => format switch
    {
        GoogleFieldMap.CreativeFormat.Video => MediaType.Video,
        GoogleFieldMap.CreativeFormat.Image => MediaType.Image,
        GoogleFieldMap.CreativeFormat.Text => MediaType.Text,
        _ => MediaType.Text,
    };

    private static int? ReadTotal(JsonObject root)
    {
        var upper = ReadInt(root, GoogleFieldMap.Response.NumMatchedResultsUpperBound);
        var exact = ReadInt(root, GoogleFieldMap.Response.NumMatchedResults);

        return upper ?? exact ?? ReadInt(root, GoogleFieldMap.Response.NumMatchedResultsLowerBound);
    }

    private static DateOnly? ReadTimestamp(JsonObject record, int field)
    {
        if (record[field.ToString(CultureInfo.InvariantCulture)] is not JsonObject timestamp)
        {
            return null;
        }

        var seconds = ReadString(timestamp, GoogleFieldMap.Timestamp.Seconds);
        if (string.IsNullOrEmpty(seconds)
            || !long.TryParse(seconds, NumberStyles.Integer, CultureInfo.InvariantCulture, out var unix))
        {
            return null;
        }

        return DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime);
    }

    private static string? ReadString(JsonObject? node, int field)
    {
        if (node is null || !node.TryGetPropertyValue(field.ToString(CultureInfo.InvariantCulture), out var value) || value is null)
        {
            return null;
        }

        return value is JsonValue scalar && scalar.TryGetValue<string>(out var text) ? text : null;
    }

    private static string? ReadNestedString(JsonObject? node, int outer, int inner) =>
        node?[outer.ToString(CultureInfo.InvariantCulture)] is JsonObject nested ? ReadString(nested, inner) : null;

    private static Uri? ReadNestedUri(JsonObject? node, int outer, int inner)
    {
        var value = ReadNestedString(node, outer, inner);

        return Uri.TryCreate(value, UriKind.Absolute, out var uri) ? uri : null;
    }

    private static int? ReadInt(JsonObject? node, int field)
    {
        if (node is null || !node.TryGetPropertyValue(field.ToString(CultureInfo.InvariantCulture), out var value) || value is null)
        {
            return null;
        }

        if (value is JsonValue scalar)
        {
            if (scalar.TryGetValue<int>(out var number))
            {
                return number;
            }

            if (scalar.TryGetValue<string>(out var text)
                && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            {
                return parsed;
            }
        }

        return null;
    }

    private static bool? ReadBool(JsonObject? node, int field)
    {
        if (node is null || !node.TryGetPropertyValue(field.ToString(CultureInfo.InvariantCulture), out var value) || value is null)
        {
            return null;
        }

        return value is JsonValue scalar && scalar.TryGetValue<bool>(out var flag) ? flag : null;
    }
}
