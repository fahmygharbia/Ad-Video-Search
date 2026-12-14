using System.Globalization;
using System.Text.Json;

namespace AdVideoSearch.Infrastructure.Sources.Meta;

/// <summary>
/// Reads the records out of the library document (design 5.1, step 6). The records ship inside
/// the 200 document as relay JSON at <c>ad_library_main.search_results_connection</c>, so the
/// parser brace-matches that object and reads it; there is no DOM walking, no scroll and no
/// second GraphQL request. Pure: a string in, a record out.
/// </summary>
public static class MetaRelayParser
{
    /// <summary>
    /// Parses one document. False means the document is not a result list at all (the key is
    /// absent or the object will not parse), which the adapter turns into a fault rather than an
    /// empty result.
    /// </summary>
    public static bool TryParse(string document, out MetaSearchPage page)
    {
        ArgumentNullException.ThrowIfNull(document);

        page = new MetaSearchPage(0, [], 0, HasNextPage: false, EndCursor: null);

        if (!MetaRelayJson.TryExtract(document, MetaEndpoints.RelaySearchKey, out var json))
        {
            return false;
        }

        JsonDocument parsed;

        try
        {
            parsed = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return false;
        }

        using (parsed)
        {
            var root = parsed.RootElement;

            var total = root.TryGetProperty("count", out var count) && count.TryGetInt32(out var value) ? value : 0;

            var records = new List<MetaRecord>();
            var skipped = 0;

            if (root.TryGetProperty("edges", out var edges) && edges.ValueKind is JsonValueKind.Array)
            {
                foreach (var edge in edges.EnumerateArray())
                {
                    if (!edge.TryGetProperty("node", out var node)
                        || !node.TryGetProperty("collated_results", out var collated)
                        || collated.ValueKind is not JsonValueKind.Array)
                    {
                        skipped++;
                        continue;
                    }

                    foreach (var item in collated.EnumerateArray())
                    {
                        var record = ReadRecord(item);

                        if (record is null)
                        {
                            skipped++;
                        }
                        else
                        {
                            records.Add(record);
                        }
                    }
                }
            }

            var hasNext = false;
            string? cursor = null;

            if (root.TryGetProperty("page_info", out var info) && info.ValueKind is JsonValueKind.Object)
            {
                hasNext = info.TryGetProperty("has_next_page", out var next) && next.ValueKind is JsonValueKind.True;
                cursor = ReadString(info, "end_cursor");
            }

            page = new MetaSearchPage(total, records, skipped, hasNext, cursor);

            return true;
        }
    }

    private static MetaRecord? ReadRecord(JsonElement record)
    {
        if (record.ValueKind is not JsonValueKind.Object)
        {
            return null;
        }

        var adArchiveId = ReadId(record, "ad_archive_id");

        if (string.IsNullOrEmpty(adArchiveId))
        {
            return null;
        }

        var snapshot = record.TryGetProperty("snapshot", out var value) && value.ValueKind is JsonValueKind.Object
            ? value
            : default;

        var cards = ReadArray(snapshot, "cards");
        var videos = ReadArray(snapshot, "videos");
        var images = ReadArray(snapshot, "images");

        var card = cards.FirstOrDefault(item => ReadString(item, "video_hd_url") is not null || ReadString(item, "video_sd_url") is not null);
        var video = videos.FirstOrDefault(item => ReadString(item, "video_hd_url") is not null || ReadString(item, "video_sd_url") is not null);

        return new MetaRecord(
            adArchiveId,
            ReadString(record, "page_name") ?? ReadString(snapshot, "page_name"),
            ReadId(record, "page_id") ?? ReadString(snapshot, "page_id"),
            ReadUnix(record, "start_date"),
            ReadUnix(record, "end_date"),
            record.TryGetProperty("is_active", out var active) && active.ValueKind is JsonValueKind.True or JsonValueKind.False
                ? active.GetBoolean()
                : null,
            ReadText(snapshot, "body") ?? ReadText(card, "body"),
            ReadString(snapshot, "title") ?? ReadString(card, "title"),
            ReadString(snapshot, "cta_text") ?? ReadString(card, "cta_text"),
            ReadString(snapshot, "link_url") ?? ReadString(card, "link_url"),
            ReadString(snapshot, "caption") ?? ReadString(card, "caption"),
            ReadString(snapshot, "display_format"),
            ReadString(images.FirstOrDefault(), "original_image_url")
                ?? ReadString(cards.FirstOrDefault(item => ReadString(item, "original_image_url") is not null), "original_image_url"),
            ReadString(card, "video_hd_url") ?? ReadString(video, "video_hd_url"),
            ReadString(card, "video_sd_url") ?? ReadString(video, "video_sd_url"),
            ReadString(video, "video_preview_image_url") ?? ReadString(card, "video_preview_image_url"),
            cards.Count);
    }

    private static List<JsonElement> ReadArray(JsonElement parent, string name)
    {
        if (parent.ValueKind is not JsonValueKind.Object
            || !parent.TryGetProperty(name, out var array)
            || array.ValueKind is not JsonValueKind.Array)
        {
            return [];
        }

        return [.. array.EnumerateArray()];
    }

    private static string? ReadString(JsonElement element, string name)
    {
        if (element.ValueKind is not JsonValueKind.Object
            || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.ToString(),
            _ => null,
        };
    }

    /// <summary>
    /// The record body arrives as an object with a text member in the capture, and the design
    /// describes it as text; both shapes are read here rather than guessed at the call site.
    /// </summary>
    private static string? ReadText(JsonElement element, string name)
    {
        if (element.ValueKind is not JsonValueKind.Object
            || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Object => ReadString(value, "text"),
            _ => null,
        };
    }

    private static string? ReadId(JsonElement element, string name) => ReadString(element, name);

    private static DateTimeOffset? ReadUnix(JsonElement element, string name)
    {
        if (element.ValueKind is not JsonValueKind.Object
            || !element.TryGetProperty(name, out var value)
            || value.ValueKind is not JsonValueKind.Number
            || !value.TryGetInt64(out var seconds)
            || seconds <= 0)
        {
            return null;
        }

        return DateTimeOffset.FromUnixTimeSeconds(seconds);
    }

    internal static string Format(DateTimeOffset value) =>
        value.ToString("O", CultureInfo.InvariantCulture);
}
