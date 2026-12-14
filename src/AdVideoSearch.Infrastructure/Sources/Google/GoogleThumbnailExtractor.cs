namespace AdVideoSearch.Infrastructure.Sources.Google;

/// <summary>
/// The thumbnail is an HTML img tag inside a field, not a URL (measured 13 December 2026).
/// This reads the src attribute out of that fragment; it never builds a URL from an id.
/// </summary>
public static class GoogleThumbnailExtractor
{
    private const string ImageTag = "<img";
    private const string SourceAttribute = "src=";

    /// <summary>Returns the absolute thumbnail URL, or null when the fragment carries none.</summary>
    public static Uri? Extract(string? fragment)
    {
        if (string.IsNullOrWhiteSpace(fragment))
        {
            return null;
        }

        var tagStart = fragment.IndexOf(ImageTag, StringComparison.OrdinalIgnoreCase);
        if (tagStart < 0)
        {
            return null;
        }

        var attributeStart = fragment.IndexOf(SourceAttribute, tagStart, StringComparison.OrdinalIgnoreCase);
        if (attributeStart < 0)
        {
            return null;
        }

        var valueStart = attributeStart + SourceAttribute.Length;
        while (valueStart < fragment.Length && char.IsWhiteSpace(fragment[valueStart]))
        {
            valueStart++;
        }

        if (valueStart >= fragment.Length)
        {
            return null;
        }

        var quote = fragment[valueStart];
        string raw;

        if (quote is '"' or '\'')
        {
            var valueEnd = fragment.IndexOf(quote, valueStart + 1);
            if (valueEnd < 0)
            {
                return null;
            }

            raw = fragment[(valueStart + 1)..valueEnd];
        }
        else
        {
            var valueEnd = fragment.IndexOfAny([' ', '>'], valueStart);
            raw = valueEnd < 0 ? fragment[valueStart..] : fragment[valueStart..valueEnd];
        }

        var decoded = System.Net.WebUtility.HtmlDecode(raw).Trim();

        return Uri.TryCreate(decoded, UriKind.Absolute, out var uri) ? uri : null;
    }
}
