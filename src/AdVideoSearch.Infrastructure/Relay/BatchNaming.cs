using AdVideoSearch.Domain.Sources;
using System.Globalization;
using System.Text;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// The naming convention (design 8.5, PRD 8.2):
/// <c>{position}_{source}_{adId}_{advertiser}_{firstShown}.mp4</c>, position zero-padded to four
/// digits, an ASCII-only slug, a 120-character cap, <c>-2</c> and <c>-3</c> on collision, Windows
/// reserved names stripped, and an RFC 5987 <c>filename*</c> on the archive itself so an Arabic
/// advertiser name survives where the archive keeps one.
/// </summary>
public static class BatchNaming
{
    /// <summary>The longest entry name the convention allows, extension included.</summary>
    public const int MaxLength = 120;

    private const string FallbackSlug = "unknown-advertiser";
    private const string FallbackAdId = "no-ad-id";
    private const string FallbackDate = "no-run-date";

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// One entry's name. <paramref name="collision"/> is 1 for the first use of a name, 2 for the
    /// second, and so on; the suffix is inserted before the extension.
    /// </summary>
    public static string EntryName(
        int position,
        SourceId source,
        string? adId,
        string? advertiser,
        DateOnly? firstShown,
        string extension,
        int collision = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(position, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(collision, 1);

        var suffix = collision > 1
            ? "-" + collision.ToString(CultureInfo.InvariantCulture)
            : string.Empty;

        var head = string.Format(
            CultureInfo.InvariantCulture,
            "{0}_{1}_{2}_",
            position.ToString("D4", CultureInfo.InvariantCulture),
            source,
            Slug(adId, FallbackAdId));

        var tail = string.Format(
            CultureInfo.InvariantCulture,
            "_{0}{1}{2}",
            firstShown?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? FallbackDate,
            suffix,
            extension);

        var room = MaxLength - head.Length - tail.Length;
        var slug = Slug(advertiser, FallbackSlug);

        if (room < 1)
        {
            // The fixed parts alone are too long: keep them and cut the whole thing to the cap,
            // which still leaves a unique name because the position leads it.
            var full = head + slug + tail;

            return Strip(full[..Math.Min(full.Length, MaxLength - extension.Length)] + extension);
        }

        if (slug.Length > room)
        {
            slug = slug[..room].TrimEnd('-');

            if (slug.Length == 0)
            {
                slug = FallbackSlug[..Math.Min(FallbackSlug.Length, room)];
            }
        }

        return Strip(head + slug + tail);
    }

    /// <summary>
    /// A name made only of ASCII letters, digits, hyphen, underscore and dot, with runs collapsed
    /// and a Windows reserved name defused. Anything outside that set (Arabic letters included) is
    /// dropped rather than transliterated, because a mangled transliteration is worse than none; the
    /// advertiser's real name survives in the manifest and in the archive's own <c>filename*</c>.
    /// </summary>
    public static string Slug(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        var builder = new StringBuilder(value.Length);
        var lastWasDash = false;

        foreach (var character in value)
        {
            if (character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9')
            {
                builder.Append(character);
                lastWasDash = false;

                continue;
            }

            if (character is '_' or '-' or '.')
            {
                if (!lastWasDash)
                {
                    builder.Append(character);
                    lastWasDash = true;
                }

                continue;
            }

            if (!lastWasDash)
            {
                builder.Append('-');
                lastWasDash = true;
            }
        }

        var slug = builder.ToString().Trim('-', '.', '_');

        while (slug.Contains("--", StringComparison.Ordinal))
        {
            slug = slug.Replace("--", "-", StringComparison.Ordinal);
        }

        if (slug.Length == 0)
        {
            return fallback;
        }

        // A dot-only or reserved stem is legal ASCII but illegal as a Windows file name.
        var stem = slug.Split('.')[0];

        return ReservedNames.Contains(stem) ? "_" + slug : slug;
    }

    /// <summary>
    /// The archive's own name, which is where the Arabic a user typed or a source returned survives:
    /// <c>filename="..."</c> is the ASCII fallback and <c>filename*=UTF-8''...</c> is what a browser
    /// that understands RFC 5987 uses.
    /// </summary>
    public static string ContentDisposition(string batchName, DateTimeOffset at)
    {
        var stamp = at.ToString("yyyy-MM-dd-HHmm", CultureInfo.InvariantCulture);
        var readable = string.IsNullOrWhiteSpace(batchName) ? "ad-video-batch" : batchName.Trim();
        var ascii = Slug(readable, "ad-video-batch") + "-" + stamp + ".zip";
        var utf8 = Uri.EscapeDataString(readable + "-" + stamp + ".zip");

        return string.Format(
            CultureInfo.InvariantCulture,
            "attachment; filename=\"{0}\"; filename*=UTF-8''{1}",
            ascii,
            utf8);
    }

    private static string Strip(string name)
    {
        var stem = name.Split('.')[0];

        return ReservedNames.Contains(stem) ? "_" + name : name;
    }
}
