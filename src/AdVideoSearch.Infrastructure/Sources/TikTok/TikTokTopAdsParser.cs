using System.Globalization;
using System.Text.Json;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// Turns one top-ads answer into the platform's code and, when the code is OK, one page of
/// records. Pure: it takes the body text and the page number, and it touches no clock, no network
/// and no disk (design 11.1, "Parser is pure").
/// </summary>
/// <remarks>
/// Every measured answer arrived as HTTP 200, so the body is the only place a refusal can be read:
/// <c>{"code":0,"msg":"OK","data":{...}}</c> on success, <c>{"code":40101,"msg":"no permission"}</c>
/// when the signature is refused, <c>{"code":40000,...}</c> when a parameter is refused. A body
/// that is not that envelope is a page change, never an empty result.
/// </remarks>
public static class TikTokTopAdsParser
{
    /// <summary>How much of a page must parse before the page counts as understood (design 4.4).</summary>
    public const double MinimumYield = TikTokEndpoints.MinimumYield;

    public const string CodeField = "code";
    public const string MessageField = "msg";
    public const string DataField = "data";
    public const string MaterialsField = "materials";
    public const string PaginationField = "pagination";
    public const string HasMoreField = "has_more";
    public const string TotalCountField = "total_count";
    public const string PageField = "page";

    public const string MaterialIdField = "id";
    public const string TitleField = "ad_title";
    public const string BrandNameField = "brand_name";
    public const string CtrField = "ctr";
    public const string LikeField = "like";
    public const string IndustryKeyField = "industry_key";
    public const string VideoInfoField = "video_info";
    public const string VideoIdField = "vid";
    public const string DurationField = "duration";
    public const string CoverField = "cover";
    public const string VideoUrlField = "video_url";
    public const string VideoUrl720pField = "720p";
    public const string WidthField = "width";
    public const string HeightField = "height";

    /// <summary>The answer, classified. A refusal carries no page.</summary>
    public static TikTokTopAdsResponse Parse(string body, int pageIndex)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            throw NotTheEnvelope("the body was empty");
        }

        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(body);
        }
        catch (JsonException error)
        {
            throw NotTheEnvelope("the body is not JSON", error);
        }

        using (document)
        {
            var root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                throw NotTheEnvelope("the body is not a JSON object");
            }

            if (!root.TryGetProperty(CodeField, out var codeElement) || !TryReadInt(codeElement, out var code))
            {
                throw NotTheEnvelope("the envelope carries no code");
            }

            var message = root.TryGetProperty(MessageField, out var messageElement)
                && messageElement.ValueKind == JsonValueKind.String
                    ? messageElement.GetString() ?? string.Empty
                    : string.Empty;

            var mapped = MapCode(code);

            if (mapped is not TikTokEnvelopeCode.Ok)
            {
                return new TikTokTopAdsResponse(code, mapped, message, Page: null);
            }

            if (!root.TryGetProperty(DataField, out var data) || data.ValueKind != JsonValueKind.Object)
            {
                throw NotTheEnvelope("the answer says OK and carries no data object");
            }

            return new TikTokTopAdsResponse(code, mapped, message, ReadPage(data, pageIndex));
        }
    }

    /// <summary>The platform's code as a member, or null for a code this build does not know.</summary>
    public static TikTokEnvelopeCode? MapCode(int code) => code switch
    {
        (int)TikTokEnvelopeCode.Ok => TikTokEnvelopeCode.Ok,
        (int)TikTokEnvelopeCode.InvalidRequest => TikTokEnvelopeCode.InvalidRequest,
        (int)TikTokEnvelopeCode.TooManyRequests => TikTokEnvelopeCode.TooManyRequests,
        (int)TikTokEnvelopeCode.SignatureRejected => TikTokEnvelopeCode.SignatureRejected,
        _ => null,
    };

    private static TikTokTopAdsPage ReadPage(JsonElement data, int pageIndex)
    {
        var ads = new List<TikTokTopAd>();
        var raw = 0;

        if (data.TryGetProperty(MaterialsField, out var materials) && materials.ValueKind == JsonValueKind.Array)
        {
            foreach (var material in materials.EnumerateArray())
            {
                raw++;

                var ad = ReadAd(material);

                if (ad is not null)
                {
                    ads.Add(ad);
                }
            }
        }

        var total = default(int?);
        var hasMore = false;

        if (data.TryGetProperty(PaginationField, out var pagination) && pagination.ValueKind == JsonValueKind.Object)
        {
            if (pagination.TryGetProperty(TotalCountField, out var totalElement) && TryReadInt(totalElement, out var totalCount))
            {
                total = totalCount;
            }

            hasMore = pagination.TryGetProperty(HasMoreField, out var hasMoreElement)
                && hasMoreElement.ValueKind == JsonValueKind.True;
        }

        return new TikTokTopAdsPage(pageIndex, ads, total, hasMore, raw);
    }

    private static TikTokTopAd? ReadAd(JsonElement material)
    {
        if (material.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var id = ReadId(material);

        if (id is null)
        {
            return null;
        }

        var video = material.TryGetProperty(VideoInfoField, out var videoElement)
            && videoElement.ValueKind == JsonValueKind.Object
                ? videoElement
                : default;

        var hasVideo = video.ValueKind == JsonValueKind.Object;

        return new TikTokTopAd(
            id,
            ReadString(material, TitleField),
            ReadString(material, BrandNameField),
            ReadDecimal(material, CtrField),
            ReadLong(material, LikeField),
            ReadString(material, IndustryKeyField),
            hasVideo ? ReadString(video, VideoIdField) : null,
            hasVideo && ReadDouble(video, DurationField) is { } seconds ? TimeSpan.FromSeconds(seconds) : null,
            hasVideo ? ReadUri(video, CoverField) : null,
            hasVideo ? ReadVideoUrl(video) : null,
            hasVideo && ReadInt(video, WidthField) is { } width ? width : null,
            hasVideo && ReadInt(video, HeightField) is { } height ? height : null);
    }

    private static Uri? ReadVideoUrl(JsonElement video)
    {
        if (!video.TryGetProperty(VideoUrlField, out var urls) || urls.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return ReadUri(urls, VideoUrl720pField);
    }

    private static string? ReadId(JsonElement material)
    {
        if (!material.TryGetProperty(MaterialIdField, out var element))
        {
            return null;
        }

        var id = element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.GetRawText(),
            _ => null,
        };

        return string.IsNullOrWhiteSpace(id) ? null : id;
    }

    private static string? ReadString(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var element) || element.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = element.GetString();

        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    private static Uri? ReadUri(JsonElement parent, string name)
    {
        var text = ReadString(parent, name);

        return text is not null && Uri.TryCreate(text, UriKind.Absolute, out var uri) ? uri : null;
    }

    private static decimal? ReadDecimal(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var element) && TryReadDouble(element, out var value) ? (decimal)value : null;

    private static double? ReadDouble(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var element) && TryReadDouble(element, out var value) ? value : null;

    private static long? ReadLong(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var element) && TryReadLong(element, out var value) ? value : null;

    private static int? ReadInt(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var element) && TryReadInt(element, out var value) ? value : null;

    private static bool TryReadInt(JsonElement element, out int value)
    {
        value = 0;

        if (element.ValueKind == JsonValueKind.Number)
        {
            if (element.TryGetInt32(out value))
            {
                return true;
            }

            if (element.TryGetDouble(out var asDouble) && asDouble is >= int.MinValue and <= int.MaxValue)
            {
                value = (int)asDouble;

                return true;
            }
        }

        if (element.ValueKind == JsonValueKind.String
            && int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
        {
            return true;
        }

        return false;
    }

    private static bool TryReadLong(JsonElement element, out long value)
    {
        value = 0;

        return element.ValueKind switch
        {
            JsonValueKind.Number => element.TryGetInt64(out value),
            JsonValueKind.String => long.TryParse(
                element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value),
            _ => false,
        };
    }

    private static bool TryReadDouble(JsonElement element, out double value)
    {
        value = 0;

        return element.ValueKind switch
        {
            JsonValueKind.Number => element.TryGetDouble(out value),
            JsonValueKind.String => double.TryParse(
                element.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value),
            _ => false,
        };
    }

    private static AdapterFaultException NotTheEnvelope(string why, Exception? inner = null)
    {
        const string Message = "TikTok answered with something that is not its JSON envelope: {0}.";

        return inner is null
            ? new AdapterFaultException(AdapterFault.Changed, string.Format(CultureInfo.InvariantCulture, Message, why))
            : new AdapterFaultException(
                AdapterFault.Changed, string.Format(CultureInfo.InvariantCulture, Message, why), inner);
    }
}
