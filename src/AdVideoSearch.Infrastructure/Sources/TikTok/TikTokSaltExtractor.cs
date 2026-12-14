using System.Text.RegularExpressions;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// Reads the signature salt out of the site's own JavaScript bundle, with one named pattern
/// (design 5.4, step 1). Pure: it takes the bundle text and returns the salt or nothing.
/// </summary>
/// <remarks>
/// The pattern is a quoted literal of 12 to 40 characters drawn from letters, digits and the five
/// punctuation marks the salt is made of, with at least three of those marks present. Run against
/// the real <c>_app</c> chunk on 13 December 2026 it matched exactly one literal in 7.3 MB of
/// minified JavaScript, and that literal was the salt.
/// <para>
/// Nothing is guessed. Zero matches or several matches both return null, because a salt chosen
/// from an ambiguous bundle is a signature that fails at the endpoint with no explanation.
/// </para>
/// </remarks>
public static class TikTokSaltExtractor
{
    /// <summary>The one pattern, named so a rotation is a single edit here.</summary>
    public const string SaltPattern = "\"([A-Za-z0-9&$#@!]{12,40})\"";

    /// <summary>How many of the punctuation marks a candidate must carry to be considered.</summary>
    public const int RequiredSpecialCharacters = 3;

    /// <summary>The punctuation the salt is built from, and the only marks a candidate may add.</summary>
    public const string SpecialCharacters = "&$#@!";

    private static readonly Regex SaltRegex = new(
        SaltPattern,
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(2));

    /// <summary>The salt in this bundle, or null when the bundle does not name exactly one.</summary>
    public static string? Extract(string? bundle)
    {
        if (string.IsNullOrEmpty(bundle))
        {
            return null;
        }

        string? found = null;

        foreach (Match match in SaltRegex.Matches(bundle))
        {
            var candidate = match.Groups[1].Value;

            if (SpecialCharacterCount(candidate) < RequiredSpecialCharacters)
            {
                continue;
            }

            // A second candidate makes the bundle ambiguous: stop rather than pick one.
            if (found is not null)
            {
                return null;
            }

            found = candidate;
        }

        return found;
    }

    private static int SpecialCharacterCount(string candidate)
    {
        var count = 0;

        foreach (var character in candidate)
        {
            if (SpecialCharacters.Contains(character))
            {
                count++;
            }
        }

        return count;
    }
}
