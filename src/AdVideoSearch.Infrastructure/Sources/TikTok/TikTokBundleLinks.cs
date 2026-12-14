using System.Text.RegularExpressions;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// Finds the script files a page loads, so the salt extractor can be pointed at the bundle that
/// carries the salt. Pure: it takes the page's HTML and returns absolute script URLs in the order
/// the page lists them.
/// </summary>
/// <remarks>
/// The page's own markup is the only honest way to find the bundle: the file name carries a
/// content hash that changes on every deploy, so a URL built from a remembered name would break
/// the day after it was written.
/// </remarks>
public static class TikTokBundleLinks
{
    /// <summary>The one pattern that reads a script source out of the page.</summary>
    public const string ScriptSourcePattern = "<script[^>]+src=\"([^\"]+)\"";

    private static readonly Regex ScriptRegex = new(
        ScriptSourcePattern,
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
        TimeSpan.FromSeconds(2));

    /// <summary>
    /// Every absolute script URL the page loads. Relative sources are resolved against the page
    /// so a same-origin chunk is not dropped.
    /// </summary>
    public static IReadOnlyList<Uri> ExtractScriptUrls(string? pageHtml, Uri pageUrl)
    {
        ArgumentNullException.ThrowIfNull(pageUrl);

        if (string.IsNullOrEmpty(pageHtml))
        {
            return [];
        }

        var urls = new List<Uri>();

        foreach (Match match in ScriptRegex.Matches(pageHtml))
        {
            if (!Uri.TryCreate(pageUrl, match.Groups[1].Value, out var url))
            {
                continue;
            }

            if (url.Scheme is "https" or "http" && !urls.Contains(url))
            {
                urls.Add(url);
            }
        }

        return urls;
    }

    /// <summary>
    /// The chunks worth reading, in order: the app chunk first because that is where the salt was
    /// measured, then the rest of the page's own scripts up to <paramref name="limit"/>.
    /// </summary>
    public static IReadOnlyList<Uri> CandidateChunks(IReadOnlyList<Uri> scripts, int limit)
    {
        ArgumentNullException.ThrowIfNull(scripts);

        if (limit < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "At least one chunk must be allowed.");
        }

        var preferred = scripts
            .Where(script => Path.GetFileName(script.AbsolutePath)
                .StartsWith(TikTokEndpoints.AppChunkFileNamePrefix, StringComparison.Ordinal))
            .ToArray();

        return preferred
            .Concat(scripts.Where(script => !preferred.Contains(script)))
            .Take(limit)
            .ToArray();
    }
}
