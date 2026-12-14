using AdVideoSearch.Infrastructure.Browser;

namespace AdVideoSearch.Tests.Sources.Support;

/// <summary>
/// A stand-in for Chrome, so the pool's queueing and recycling can be tested on their own: it
/// counts the sessions it hands out, holds each fetch for a moment, and records the highest number
/// of fetches that ever ran at once.
/// </summary>
internal sealed class FakeBrowserProcessFactory : IBrowserProcessFactory
{
    private int _active;
    private int _peak;
    private int _sessions;
    private int _processes;

    public TimeSpan Hold { get; set; } = TimeSpan.FromMilliseconds(80);

    public int SessionsCreated => Volatile.Read(ref _sessions);

    public int ProcessesLaunched => Volatile.Read(ref _processes);

    public int PeakConcurrentFetches => Volatile.Read(ref _peak);

    public Task<IBrowserProcess> LaunchAsync(CancellationToken ct)
    {
        Interlocked.Increment(ref _processes);

        return Task.FromResult<IBrowserProcess>(new Process(this));
    }

    private sealed class Process : IBrowserProcess
    {
        private readonly FakeBrowserProcessFactory _factory;

        internal Process(FakeBrowserProcessFactory factory)
        {
            _factory = factory;
            StartedAt = DateTimeOffset.UtcNow;
        }

        public DateTimeOffset StartedAt { get; }

        public int SearchesServed => 0;

        public bool IsClosed => false;

        public Task<IBrowserSession> CreateSessionAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref _factory._sessions);

            return Task.FromResult<IBrowserSession>(new Session(_factory));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Session : IBrowserSession
    {
        private readonly FakeBrowserProcessFactory _factory;
        private int _searches;

        internal Session(FakeBrowserProcessFactory factory)
        {
            _factory = factory;
            SessionId = Guid.NewGuid().ToString("N");
        }

        public string SessionId { get; }

        public int SearchesUsed => Volatile.Read(ref _searches);

        public bool IsUsable => true;

        public async Task<BrowserDocument> FetchAsync(BrowserRequest request, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(request);

            var active = Interlocked.Increment(ref _factory._active);

            while (true)
            {
                var peak = Volatile.Read(ref _factory._peak);

                if (active <= peak || Interlocked.CompareExchange(ref _factory._peak, active, peak) == peak)
                {
                    break;
                }
            }

            try
            {
                await Task.Delay(_factory.Hold, ct).ConfigureAwait(false);

                Interlocked.Increment(ref _searches);

                return new BrowserDocument(
                    request.Url,
                    request.Url,
                    200,
                    MetaDocuments.Small(2),
                    RequestsIssued: 3,
                    RequestsAborted: 1,
                    ChallengeHandled: false,
                    TimeSpan.FromMilliseconds(_factory.Hold.TotalMilliseconds));
            }
            finally
            {
                Interlocked.Decrement(ref _factory._active);
            }
        }
    }
}
