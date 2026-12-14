using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// The adapter's side of the host (design 3.1, 14 decision 2): the pool lives in the browser host
/// process, and this client leases a session from it over local HTTP. A search that finds both
/// sessions busy is told so, and never opens a browser of its own.
/// </summary>
public sealed class BrowserHostPool : IBrowserSessionPool, IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly HttpClient _http;
    private bool _disposed;

    public BrowserHostPool(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));

        if (_http.BaseAddress is null)
        {
            throw new ArgumentException("The browser host client needs a base address.", nameof(http));
        }
    }

    public async Task<IBrowserSessionLease> AcquireAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using var response = await _http
            .PostAsync(new Uri("sessions", UriKind.Relative), content: null, ct)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            throw await FaultAsync(response, ct).ConfigureAwait(false);
        }

        var lease = await response.Content
            .ReadFromJsonAsync<SessionLeaseDto>(SerializerOptions, ct)
            .ConfigureAwait(false);

        if (lease is null || string.IsNullOrEmpty(lease.SessionId))
        {
            throw new BrowserFaultException(BrowserFault.Upstream, "The browser host answered a session lease with no session id.");
        }

        return new HttpLease(this, lease.SessionId);
    }

    /// <summary>What the host says it is doing, for health checks and for the tests.</summary>
    public async Task<BrowserPoolSnapshot?> SnapshotAsync(CancellationToken ct)
    {
        using var response = await _http
            .GetAsync(new Uri("pool", UriKind.Relative), ct)
            .ConfigureAwait(false);

        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content
            .ReadFromJsonAsync<BrowserPoolSnapshot>(SerializerOptions, ct)
            .ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _http.Dispose();
    }

    internal static async Task<BrowserFaultException> FaultAsync(HttpResponseMessage response, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(response);

        BrowserFaultDto? fault = null;

        try
        {
            fault = await response.Content
                .ReadFromJsonAsync<BrowserFaultDto>(SerializerOptions, ct)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            // A host that answered with something that is not our fault shape.
        }

        var kind = fault is not null && Enum.TryParse<BrowserFault>(fault.Fault, ignoreCase: true, out var parsed)
            ? parsed
            : response.StatusCode is HttpStatusCode.ServiceUnavailable ? BrowserFault.Busy : BrowserFault.Upstream;

        return new BrowserFaultException(
            kind,
            fault?.Message ?? $"The browser host answered HTTP {(int)response.StatusCode}.",
            (int)response.StatusCode);
    }

    private sealed class HttpLease : IBrowserSessionLease
    {
        private readonly BrowserHostPool _pool;
        private int _released;

        internal HttpLease(BrowserHostPool pool, string sessionId)
        {
            _pool = pool;
            Session = new HttpSession(pool._http, sessionId);
        }

        public IBrowserSession Session { get; }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 1)
            {
                return;
            }

            try
            {
                using var response = await _pool._http
                    .DeleteAsync(new Uri($"sessions/{Session.SessionId}", UriKind.Relative), CancellationToken.None)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException)
            {
                // A host that has gone away has already taken the session back with it.
            }
        }
    }

    private sealed class HttpSession : IBrowserSession
    {
        private readonly HttpClient _http;

        internal HttpSession(HttpClient http, string sessionId)
        {
            _http = http;
            SessionId = sessionId;
        }

        public string SessionId { get; }

        public int SearchesUsed => 0;

        public bool IsUsable => true;

        public async Task<BrowserDocument> FetchAsync(BrowserRequest request, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(request);

            var body = new FetchRequestDto(
                request.Url.AbsoluteUri,
                request.DocumentMarker,
                request.ChallengeTimeout is { } window ? (int)Math.Ceiling(window.TotalSeconds) : null);

            using var response = await _http
                .PostAsJsonAsync(new Uri($"sessions/{SessionId}/fetch", UriKind.Relative), body, SerializerOptions, ct)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw await FaultAsync(response, ct).ConfigureAwait(false);
            }

            var document = await response.Content
                .ReadFromJsonAsync<FetchResponseDto>(SerializerOptions, ct)
                .ConfigureAwait(false);

            if (document is null)
            {
                throw new BrowserFaultException(BrowserFault.Upstream, "The browser host answered a fetch with no document.");
            }

            return new BrowserDocument(
                request.Url,
                Uri.TryCreate(document.FinalUrl, UriKind.Absolute, out var finalUrl) ? finalUrl : null,
                document.StatusCode,
                document.Html,
                document.RequestsIssued,
                document.RequestsAborted,
                document.ChallengeHandled,
                TimeSpan.FromMilliseconds(document.ElapsedMs));
        }
    }
}
