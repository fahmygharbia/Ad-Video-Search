using AdVideoSearch.Domain.Sources;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Infrastructure;

/// <summary>
/// The one door every upstream call goes through (design 5.5): the per-source token bucket, the
/// daily ceiling and the per-source timeout are enforced here, so no adapter can make an
/// unaccounted request and no adapter can hang the orchestrator.
/// </summary>
public sealed class HttpUpstreamFetcher : IUpstreamFetcher, IDisposable
{
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;
    private readonly UpstreamPolicy _policy;
    private readonly ConcurrentDictionary<(SourceId, SourceSurface), TokenBucket> _buckets = new();
    private readonly ConcurrentDictionary<SourceId, DailyCounter> _daily = new();

    public HttpUpstreamFetcher(HttpClient http, TimeProvider clock, UpstreamPolicy policy)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    /// <summary>One row per call, which is the evidence that we stayed inside the boundary.</summary>
    public ConcurrentQueue<UpstreamCallLog> Log { get; } = new();

    public async Task<UpstreamResponse> SendAsync(UpstreamRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var daily = _daily.GetOrAdd(request.Source, _ => new DailyCounter());
        var today = _clock.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        if (!daily.TryIncrement(today, _policy.DailyCeiling(request.Source)))
        {
            Log.Enqueue(new UpstreamCallLog(request.Source, request.Url.AbsolutePath, 0, TimeSpan.Zero, "daily-ceiling"));
            throw new AdapterFaultException(
                AdapterFault.Throttled,
                $"The daily request ceiling for {request.Source} is spent.");
        }

        var bucket = _buckets.GetOrAdd(
            (request.Source, request.Surface),
            _ => new TokenBucket(_policy.Rate(request.Source, request.Surface), _clock));

        await bucket.WaitAsync(ct).ConfigureAwait(false);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_policy.PerSourceTimeout);

        using var message = new HttpRequestMessage(request.Method, request.Url);

        if (request.FormBody is not null)
        {
            message.Content = new StringContent(request.FormBody);
            message.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(request.ContentType ?? "text/plain");
        }

        foreach (var header in request.Headers)
        {
            message.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        var started = _clock.GetTimestamp();

        try
        {
            using var response = await _http
                .SendAsync(message, HttpCompletionOption.ResponseContentRead, timeout.Token)
                .ConfigureAwait(false);

            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);

            Log.Enqueue(new UpstreamCallLog(
                request.Source,
                request.Url.AbsolutePath,
                (int)response.StatusCode,
                _clock.GetElapsedTime(started),
                response.IsSuccessStatusCode ? "ok" : "status"));

            return new UpstreamResponse(
                (int)response.StatusCode,
                body,
                response.Content.Headers.ContentType?.ToString());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.Enqueue(new UpstreamCallLog(request.Source, request.Url.AbsolutePath, 0, _clock.GetElapsedTime(started), "timeout"));

            throw new AdapterFaultException(
                AdapterFault.Timeout,
                $"{request.Source} did not answer inside {_policy.PerSourceTimeout.TotalSeconds:0} seconds.");
        }
        catch (HttpRequestException error)
        {
            Log.Enqueue(new UpstreamCallLog(request.Source, request.Url.AbsolutePath, 0, _clock.GetElapsedTime(started), "upstream"));

            throw new AdapterFaultException(AdapterFault.Upstream, error.Message, error);
        }
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>The politeness numbers the fetcher enforces, per source and surface.</summary>
public sealed class UpstreamPolicy
{
    private readonly Dictionary<(SourceId, SourceSurface), SourceRateProfile> _rates;
    private readonly Dictionary<SourceId, int> _ceilings;

    public UpstreamPolicy(
        IEnumerable<SourceCapabilities> capabilities,
        TimeSpan perSourceTimeout)
    {
        ArgumentNullException.ThrowIfNull(capabilities);

        var declared = capabilities.ToArray();
        _rates = declared.ToDictionary(capability => (capability.Source, capability.Surface), capability => capability.Rate);
        _ceilings = declared
            .GroupBy(capability => capability.Source)
            .ToDictionary(group => group.Key, group => group.First().Rate.DailyRequestCeiling);
        PerSourceTimeout = perSourceTimeout;
    }

    public TimeSpan PerSourceTimeout { get; }

    public SourceRateProfile Rate(SourceId source, SourceSurface surface) =>
        _rates.TryGetValue((source, surface), out var rate)
            ? rate
            : throw new InvalidOperationException($"No rate profile is registered for {source}/{surface}.");

    public int DailyCeiling(SourceId source) =>
        _ceilings.TryGetValue(source, out var ceiling) ? ceiling : int.MaxValue;
}

/// <summary>One upstream call, recorded for the request log (design 5.5, 9.1).</summary>
public sealed record UpstreamCallLog(
    SourceId Source,
    string Path,
    int Status,
    TimeSpan Elapsed,
    string Outcome);

/// <summary>A continuously refilled bucket: one request a second with a burst of four for Google.</summary>
public sealed class TokenBucket
{
    private readonly double _ratePerSecond;
    private readonly int _burst;
    private readonly TimeProvider _clock;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private double _tokens;
    private long _lastRefill;

    public TokenBucket(SourceRateProfile profile, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(profile);

        _ratePerSecond = profile.RequestsPerSecond;
        _burst = profile.Burst;
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _tokens = profile.Burst;
        _lastRefill = clock.GetTimestamp();
    }

    public async Task WaitAsync(CancellationToken ct)
    {
        while (true)
        {
            TimeSpan wait;

            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                Refill();

                if (_tokens >= 1)
                {
                    _tokens -= 1;
                    return;
                }

                wait = TimeSpan.FromSeconds((1 - _tokens) / _ratePerSecond);
            }
            finally
            {
                _gate.Release();
            }

            await Task.Delay(wait, _clock, ct).ConfigureAwait(false);
        }
    }

    private void Refill()
    {
        var now = _clock.GetTimestamp();
        var elapsed = _clock.GetElapsedTime(_lastRefill, now).TotalSeconds;

        if (elapsed > 0)
        {
            _tokens = Math.Min(_burst, _tokens + (elapsed * _ratePerSecond));
            _lastRefill = now;
        }
    }
}

/// <summary>The daily ceiling that sits above the bucket as the backstop against a bug.</summary>
public sealed class DailyCounter
{
    private readonly Lock _gate = new();
    private string _day = string.Empty;
    private int _count;

    public bool TryIncrement(string day, int ceiling)
    {
        lock (_gate)
        {
            if (!string.Equals(_day, day, StringComparison.Ordinal))
            {
                _day = day;
                _count = 0;
            }

            if (_count >= ceiling)
            {
                return false;
            }

            _count++;

            return true;
        }
    }
}
