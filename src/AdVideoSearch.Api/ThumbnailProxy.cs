using AdVideoSearch.Infrastructure.Sources.Google;
using AdVideoSearch.Infrastructure.Sources.Meta;
using AdVideoSearch.Infrastructure.Sources.TikTok;

namespace AdVideoSearch.Api;

/// <summary>One image the proxy agreed to fetch, with the type it arrived as.</summary>
public sealed record ProxiedImage(byte[] Bytes, string ContentType);

/// <summary>
/// The image proxy the design puts between the grid and the platforms (PRD 5.2, 5.5): the browser
/// never contacts a platform CDN, so a thumbnail cannot leak a user's address to the source.
/// It is not an open proxy: the host must be one the sources themselves declare, in their own
/// endpoints classes, and the answer must be an image inside a byte cap (design 8.6).
/// </summary>
public sealed class ThumbnailProxy : IDisposable
{
    private const int MaxBytes = 6 * 1024 * 1024;

    private static readonly string[] AllowedHostSuffixes =
    [
        .. MetaEndpoints.ThumbnailHostSuffixes,
        .. GoogleEndpoints.ThumbnailHostSuffixes,
        .. TikTokEndpoints.ThumbnailHostSuffixes,
    ];

    private readonly HttpClient _http;

    public ThumbnailProxy()
        : this(new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }, disposeHandler: true)
        {
            Timeout = TimeSpan.FromSeconds(10),
        })
    {
    }

    public ThumbnailProxy(HttpClient http) => _http = http ?? throw new ArgumentNullException(nameof(http));

    /// <summary>True when the host belongs to a source that serves creative images.</summary>
    public static bool IsAllowed(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps
        && AllowedHostSuffixes.Any(suffix =>
            uri.Host.Equals(suffix, StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase));

    /// <summary>Fetches one image, or null when the URL is not allowed, is not an image, or fails.</summary>
    public async Task<ProxiedImage?> FetchAsync(string? url, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !IsAllowed(uri))
        {
            return null;
        }

        try
        {
            using var response = await _http
                .GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var contentType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;

            if (!contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (response.Content.Headers.ContentLength is { } length && length > MaxBytes)
            {
                return null;
            }

            await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[64 * 1024];

            while (true)
            {
                var read = await body.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                if (buffer.Length + read > MaxBytes)
                {
                    return null;
                }

                buffer.Write(chunk, 0, read);
            }

            return new ProxiedImage(buffer.ToArray(), contentType);
        }
        catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    public void Dispose() => _http.Dispose();
}
