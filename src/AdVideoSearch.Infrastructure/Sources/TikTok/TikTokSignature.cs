using System.Security.Cryptography;
using System.Text;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// The <c>user-sign</c> header, computed in one place and nowhere else (design 5.4, step 1).
/// </summary>
/// <remarks>
/// Measured on 13 December 2026: the endpoint accepts a request only when <c>user-sign</c> is the
/// fold below, and answers HTTP 200 with <c>{"code":40101,"msg":"no permission"}</c> for anything
/// else. The digest is md5 over the salt, the web id and the epoch-seconds timestamp joined by
/// hyphens; the header is the first sixteen hex digits of that digest, each one the XOR of a digit
/// with the digit sixteen places after it.
/// <para>
/// The design says the signature is computed from "the salt, the path, the timestamp and the
/// web-id". The path is not part of it: the endpoint answers code 0 for a signature built without
/// it, which is what this type does. The salt is not here either: it rotates on any deploy and is
/// configuration (see <see cref="TikTokOptions.Salt"/> and <see cref="TikTokSaltProvider"/>).
/// </para>
/// </remarks>
public static class TikTokSignature
{
    /// <summary>The md5 digest is 32 hex digits, and the header folds them in pairs.</summary>
    public const int DigestLength = 32;

    /// <summary>The length of the <c>user-sign</c> header value.</summary>
    public const int SignatureLength = DigestLength / 2;

    /// <summary>The separator between the salt, the web id and the timestamp.</summary>
    public const char PartSeparator = '-';

    /// <summary>
    /// Computes the <c>user-sign</c> header for one request. Pure: the same three inputs always
    /// give the same sixteen characters, with no clock and no network inside.
    /// </summary>
    public static string Compute(string salt, string webId, string timestamp)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(salt);
        ArgumentException.ThrowIfNullOrWhiteSpace(webId);
        ArgumentException.ThrowIfNullOrWhiteSpace(timestamp);

        var material = string.Concat(salt, PartSeparator, webId, PartSeparator, timestamp);
        var digest = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(material)));

        var signature = new char[SignatureLength];

        for (var index = 0; index < SignatureLength; index++)
        {
            var head = HexValue(digest[index]);
            var tail = HexValue(digest[index + SignatureLength]);

            signature[index] = HexDigit(head ^ tail);
        }

        return new string(signature);
    }

    private static int HexValue(char digit) => digit switch
    {
        >= '0' and <= '9' => digit - '0',
        >= 'a' and <= 'f' => digit - 'a' + 10,
        >= 'A' and <= 'F' => digit - 'A' + 10,
        _ => throw new ArgumentOutOfRangeException(nameof(digit), digit, "An md5 digest holds hex digits only."),
    };

    private static char HexDigit(int value) => value < 10 ? (char)('0' + value) : (char)('a' + (value - 10));
}
