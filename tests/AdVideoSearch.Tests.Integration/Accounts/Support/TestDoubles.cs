using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using System.Net;
using System.Runtime.CompilerServices;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// Gives every in-memory request the loopback address a real server reports, so the code that
/// records the address an acceptance came from runs the way it does in production. The in-memory
/// transport has no socket, so without this the address is simply absent.
/// </summary>
internal sealed class LoopbackAddressFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        ArgumentNullException.ThrowIfNull(next);

        return app =>
        {
            app.Use((context, following) =>
            {
                context.Connection.RemoteIpAddress ??= IPAddress.Loopback;

                return following(context);
            });

            next(app);
        };
    }
}

/// <summary>A clock the tests move, so a window can roll and an account can age without waiting.</summary>
public sealed class TestClock : TimeProvider
{
    private DateTimeOffset _now;

    public TestClock(DateTimeOffset now) => _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>
/// Answers every upstream call from recorded bodies, cycling through them, so a test can run
/// twenty searches against one set of fixtures without re-queueing anything.
/// </summary>
public sealed class CyclingFetcher : IUpstreamFetcher
{
    private readonly Dictionary<string, string[]> _bodies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _taken = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();

    public CyclingFetcher With(string path, params string[] bodies)
    {
        _bodies[path] = bodies;

        return this;
    }

    public int Calls { get; private set; }

    public Task<UpstreamResponse> SendAsync(UpstreamRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        lock (_gate)
        {
            Calls++;

            if (!_bodies.TryGetValue(request.Url.AbsolutePath, out var bodies))
            {
                throw new InvalidOperationException($"No recorded response for {request.Url.AbsolutePath}.");
            }

            var taken = _taken.GetValueOrDefault(request.Url.AbsolutePath);
            _taken[request.Url.AbsolutePath] = taken + 1;

            return Task.FromResult(new UpstreamResponse(200, bodies[taken % bodies.Length], "application/json"));
        }
    }
}

/// <summary>
/// Holds the first upstream call open until the test releases it, which is how a search is kept
/// in flight while a second one arrives.
/// </summary>
public sealed class GatedFetcher : IUpstreamFetcher
{
    private readonly IUpstreamFetcher _inner;
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _held;

    public GatedFetcher(IUpstreamFetcher inner) => _inner = inner ?? throw new ArgumentNullException(nameof(inner));

    /// <summary>Completes once a search is waiting on the gate.</summary>
    public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsHolding => Volatile.Read(ref _held) == 1;

    public void Release() => _gate.TrySetResult();

    public async Task<UpstreamResponse> SendAsync(UpstreamRequest request, CancellationToken ct)
    {
        if (Interlocked.CompareExchange(ref _held, 1, 0) == 0)
        {
            Waiting.TrySetResult();

            await _gate.Task.WaitAsync(ct).ConfigureAwait(false);
        }

        return await _inner.SendAsync(request, ct).ConfigureAwait(false);
    }
}

/// <summary>
/// A source that resolves media to a test host, so the download routes can be exercised without a
/// platform. It declares Google's identity because that is the source the recorded search fixtures
/// answer for.
/// </summary>
public sealed class StubMediaAdapter : IAdSourceAdapter
{
    private static readonly SourceCapabilities Declared = new(
        SourceId.Google,
        SourceSurface.TransparencyCenter,
        "Test media source",
        supportsKeyword: true,
        supportsCountry: true,
        supportsDateRangePush: false,
        supportsPaging: false,
        maxRecordsPerFetch: 40,
        new Dictionary<AdField, FieldAvailability>(),
        MediaAvailability.DirectFile,
        new SourceRateProfile(20, 20, 100_000));

    public Uri MediaUrl { get; set; } = new("http://127.0.0.1:1/media.mp4");

    public SourceId Source => SourceId.Google;

    public SourceSurface Surface => SourceSurface.TransparencyCenter;

    public SourceCapabilities Capabilities => Declared;

    public async IAsyncEnumerable<AdPage> SearchAsync(AdQuery query, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(false);

        yield break;
    }

    public Task<AdDetail> GetDetailAsync(AdRef adRef, CancellationToken ct) =>
        throw new AdapterFaultException(AdapterFault.NotSupported, "This test source has no detail page.");

    public Task<MediaDescriptor> ResolveMediaAsync(AdRef adRef, CancellationToken ct) =>
        Task.FromResult(new MediaDescriptor(MediaUrl, "video/mp4", supportsRange: false, expiresAt: null));
}
