using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Search;

/// <summary>
/// The cache key (design 7.1): a hash over the normalized keyword, the country, the date range in
/// whole days, the sorted source-and-surface set and video-only. No filters, no sort, no user, no
/// page, so two searches that differ only in presentation share one entry.
/// </summary>
public static class SearchCacheKey
{
    public const string Prefix = "srch:v1:";

    public static string For(SearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var sources = string.Join(
            ',',
            request.Sources.Select(source => source.ToString()).OrderBy(name => name, StringComparer.Ordinal));

        var material = string.Join(
            '\u001f',
            Normalize(request.Keyword.Value),
            request.Country.ToString(),
            request.DateRange.From.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            request.DateRange.To.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            sources,
            request.VideoOnly ? "video" : "all");

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(material));

        return Prefix + Convert.ToHexStringLower(hash);
    }

    /// <summary>Lower-case, trim, collapse spaces, fold diacritics, sort words (design 7.1).</summary>
    public static string Normalize(string keyword)
    {
        ArgumentNullException.ThrowIfNull(keyword);

        var folded = new StringBuilder(keyword.Length);
        foreach (var character in keyword.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != System.Globalization.UnicodeCategory.NonSpacingMark)
            {
                folded.Append(character);
            }
        }

        var words = folded
            .ToString()
            .Normalize(NormalizationForm.FormC)
            .ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        Array.Sort(words, StringComparer.Ordinal);

        return string.Join(' ', words);
    }
}
