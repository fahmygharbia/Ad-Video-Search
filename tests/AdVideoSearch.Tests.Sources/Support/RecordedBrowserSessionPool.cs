using AdVideoSearch.Infrastructure.Browser;

namespace AdVideoSearch.Tests.Sources.Support;

/// <summary>
/// A pool that answers from a recorded document instead of a browser, so an adapter contract test
/// exercises the real adapter, the real URL builder and the real parser against the document the
/// platform actually served. The real browser is tested separately, against a local challenge
/// server (design 11.2); this is the part that must not need Chrome.
/// </summary>
public sealed class RecordedBrowserSessionPool : IBrowserSessionPool
{
    private readonly Queue<Answer> _answers = new();
    private readonly List<BrowserRequest> _requests = [];

    public int AcquireCount { get; private set; }

    /// <summary>Every document request the adapter made, in order.</summary>
    public IReadOnlyList<BrowserRequest> Requests => _requests;

    public RecordedBrowserSessionPool Document(string html, int statusCode = 200, bool challengeHandled = false)
    {
        ArgumentNullException.ThrowIfNull(html);

        _answers.Enqueue(new Answer(html, statusCode, challengeHandled, null));

        return this;
    }

    public RecordedBrowserSessionPool Fault(BrowserFault fault, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);

        _answers.Enqueue(new Answer(null, 0, false, new BrowserFaultException(fault, message)));

        return this;
    }

    public Task<IBrowserSessionLease> AcquireAsync(CancellationToken ct)
    {
        AcquireCount++;

        if (_answers.Count == 0)
        {
            throw new InvalidOperationException(
                "The adapter asked for one more session than the recorded set holds.");
        }

        return Task.FromResult<IBrowserSessionLease>(new Lease(new Session(this)));
    }

    private sealed record Answer(string? Html, int StatusCode, bool ChallengeHandled, BrowserFaultException? Fault);

    private sealed class Session : IBrowserSession
    {
        private readonly RecordedBrowserSessionPool _pool;

        internal Session(RecordedBrowserSessionPool pool) => _pool = pool;

        public string SessionId => "recorded";

        public int SearchesUsed => 0;

        public bool IsUsable => true;

        public Task<BrowserDocument> FetchAsync(BrowserRequest request, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(request);

            _pool._requests.Add(request);

            var answer = _pool._answers.Dequeue();

            if (answer.Fault is not null)
            {
                throw answer.Fault;
            }

            return Task.FromResult(new BrowserDocument(
                request.Url,
                request.Url,
                answer.StatusCode,
                answer.Html ?? string.Empty,
                RequestsIssued: 12,
                RequestsAborted: 4,
                answer.ChallengeHandled,
                TimeSpan.FromSeconds(MetaTimings)));
        }

        /// <summary>The measured cost of one search, so a test asserts the shape, not the clock.</summary>
        private const double MetaTimings = 3.9;
    }

    private sealed class Lease : IBrowserSessionLease
    {
        internal Lease(IBrowserSession session) => Session = session;

        public IBrowserSession Session { get; }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
