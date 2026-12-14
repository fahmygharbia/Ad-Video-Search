using System.Security.Cryptography;
using System.Text;

namespace AdVideoSearch.Api.Accounts;

/// <summary>
/// Turns the caller's address into the hash stored with a terms acceptance (design 9.1: ip_hash).
/// The raw address is never written: the record proves an acceptance happened without keeping
/// where it happened from, and the pepper keeps the hash from being reversible by enumeration.
/// </summary>
public sealed class IpHasher
{
    private readonly byte[] _pepper;

    public IpHasher(AccountOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _pepper = Encoding.UTF8.GetBytes(options.IpHashPepper ?? string.Empty);
    }

    public string? Hash(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var bytes = Encoding.UTF8.GetBytes(address);

        var digest = _pepper.Length == 0
            ? SHA256.HashData(bytes)
            : HMACSHA256.HashData(_pepper, bytes);

        return Convert.ToHexStringLower(digest);
    }
}
