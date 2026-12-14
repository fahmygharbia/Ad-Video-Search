using AdVideoSearch.Domain.Sources;
using System.Globalization;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure.Sources.TikTok;

/// <summary>
/// The salt the <c>user-sign</c> header is built from, and the one place that decides where it
/// comes from: configuration first, the site's own bundle when configuration is empty or stale,
/// and a refresh on demand when the endpoint refuses a signature (design 5.4, step 1).
/// </summary>
/// <remarks>
/// The salt is a public constant inside the site's JavaScript, so it rotates on any deploy without
/// a note. Two mechanisms follow from that: the value is configuration, so a rotation is an
/// appsettings or environment change and not a code change; and it is cached in this process only,
/// for one hour, never in a shared cache, because it belongs to this adapter's internals.
/// </remarks>
public sealed class TikTokSaltProvider
{
    private readonly IUpstreamFetcher _fetcher;
    private readonly TikTokOptions _options;
    private readonly TimeProvider _clock;
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    private string? _salt;
    private DateTimeOffset _freshUntil = DateTimeOffset.MinValue;

    public TikTokSaltProvider(IUpstreamFetcher fetcher, TikTokOptions options, TimeProvider clock)
    {
        _fetcher = fetcher ?? throw new ArgumentNullException(nameof(fetcher));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>The salt to sign with now, resolving it first when the cache is empty or stale.</summary>
    public async Task<string> CurrentAsync(CancellationToken ct)
    {
        // A configured salt is used as it stands on a cold start: the bundle is only read when the
        // configuration is empty, when the cached value has aged out, or after a refusal.
        if (_salt is null && !string.IsNullOrWhiteSpace(_options.Salt))
        {
            Remember(_options.Salt, _options.SaltTtl);

            return _options.Salt;
        }

        if (TryRead(out var cached))
        {
            return cached;
        }

        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            // Another caller may have resolved it while this one waited.
            if (TryRead(out cached))
            {
                return cached;
            }

            if (_options.ExtractSaltFromBundle)
            {
                var extracted = await TryExtractAsync(ct).ConfigureAwait(false);

                if (extracted is not null)
                {
                    Remember(extracted, _options.SaltTtl);

                    return extracted;
                }
            }

            if (!string.IsNullOrWhiteSpace(_options.Salt))
            {
                // The bundle could not be read, so the configured salt is used and the bundle is
                // not refetched on every search.
                Remember(_options.Salt, _options.ExtractSaltFromBundle ? _options.FailedExtractionRetry : _options.SaltTtl);

                return _options.Salt;
            }

            throw new AdapterFaultException(
                AdapterFault.Changed,
                "The TikTok signature salt is neither configured nor readable from the site bundle, so no request can be signed.");
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>
    /// Reads the salt again from the site bundle, for the one retry after a refused signature.
    /// Returns null when the bundle cannot be read or still names the salt already in use, which
    /// is the signal that a second attempt would fail the same way.
    /// </summary>
    public async Task<string?> TryRefreshAsync(CancellationToken ct)
    {
        if (!_options.ExtractSaltFromBundle)
        {
            return null;
        }

        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            var extracted = await TryExtractAsync(ct).ConfigureAwait(false);

            if (extracted is null)
            {
                return null;
            }

            if (string.Equals(extracted, _salt, StringComparison.Ordinal))
            {
                Remember(extracted, _options.SaltTtl);

                return null;
            }

            Remember(extracted, _options.SaltTtl);

            return extracted;
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    /// <summary>The salt in use, for a diagnostic line. Never the header itself.</summary>
    public string? CurrentOrDefault => _salt;

    private bool TryRead(out string salt)
    {
        lock (_gate)
        {
            if (_salt is not null && _freshUntil > _clock.GetUtcNow())
            {
                salt = _salt;

                return true;
            }
        }

        salt = string.Empty;

        return false;
    }

    private void Remember(string salt, TimeSpan lifetime)
    {
        lock (_gate)
        {
            _salt = salt;
            _freshUntil = _clock.GetUtcNow() + lifetime;
        }
    }

    /// <summary>
    /// Reads the site page, then the script files it names, and returns the first salt the
    /// extractor recognises. Every request goes through the shared fetcher, so a refresh is
    /// counted and rate-limited like any other upstream call.
    /// </summary>
    private async Task<string?> TryExtractAsync(CancellationToken ct)
    {
        var pageUrl = TikTokEndpoints.SaltPageUrl();
        var page = await TrySendAsync(HttpMethod.Get, pageUrl, ct).ConfigureAwait(false);

        if (page is null)
        {
            return null;
        }

        var chunks = TikTokBundleLinks.CandidateChunks(
            TikTokBundleLinks.ExtractScriptUrls(page, pageUrl),
            TikTokEndpoints.MaxBundleChunks);

        foreach (var chunk in chunks)
        {
            ct.ThrowIfCancellationRequested();

            var script = await TrySendAsync(HttpMethod.Get, chunk, ct).ConfigureAwait(false);

            if (script is null)
            {
                continue;
            }

            var salt = TikTokSaltExtractor.Extract(script);

            if (salt is not null)
            {
                return salt;
            }
        }

        return null;
    }

    private async Task<string?> TrySendAsync(HttpMethod method, Uri url, CancellationToken ct)
    {
        try
        {
            var response = await _fetcher
                .SendAsync(
                    new UpstreamRequest(SourceId.TikTok, SourceSurface.CreativeCenter, method, url, null, null),
                    ct)
                .ConfigureAwait(false);

            return response.IsSuccess
                ? response.Body
                : null;
        }
        catch (AdapterFaultException)
        {
            // A salt refresh is best effort: a throttle or a timeout here must not become the
            // search's own fault, so the caller falls back to the salt it already has.
            return null;
        }
    }

    public override string ToString() =>
        string.Format(
            CultureInfo.InvariantCulture,
            "TikTokSaltProvider(salt={0}, bundleExtraction={1})",
            _salt is null ? "unresolved" : "resolved",
            _options.ExtractSaltFromBundle);
}
