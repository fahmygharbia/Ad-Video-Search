using System.Globalization;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// Builds the three headers the endpoint requires, and owns the clock that stamps them
/// (design 5.4, step 1). This is the only place a request is signed.
/// </summary>
/// <remarks>
/// The timestamp is epoch seconds and the endpoint is strict about it, so it comes from the
/// injected <see cref="TimeProvider"/> rather than from a static clock: a test can sign a request
/// for a fixed moment and assert the header against a known answer.
/// </remarks>
public sealed class TikTokSignatureProvider
{
    private readonly TikTokSaltProvider _salt;
    private readonly TikTokOptions _options;
    private readonly TimeProvider _clock;

    public TikTokSignatureProvider(TikTokSaltProvider salt, TikTokOptions options, TimeProvider clock)
    {
        _salt = salt ?? throw new ArgumentNullException(nameof(salt));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>The headers for one request, signed for the moment this is called.</summary>
    public async Task<IReadOnlyDictionary<string, string>> HeadersAsync(CancellationToken ct)
    {
        var salt = await _salt.CurrentAsync(ct).ConfigureAwait(false);
        var timestamp = Timestamp();

        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [TikTokEndpoints.WebIdHeader] = _options.WebId,
            [TikTokEndpoints.TimestampHeader] = timestamp,
            [TikTokEndpoints.UserSignHeader] = TikTokSignature.Compute(salt, _options.WebId, timestamp),
        };
    }

    /// <summary>Reads the salt again after a refusal; null when a retry would use the same salt.</summary>
    public Task<string?> TryRefreshAsync(CancellationToken ct) => _salt.TryRefreshAsync(ct);

    /// <summary>The timestamp header for a given moment, in the format the endpoint reads.</summary>
    public static string TimestampAt(DateTimeOffset moment) =>
        moment.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);

    private string Timestamp() => TimestampAt(_clock.GetUtcNow());
}
