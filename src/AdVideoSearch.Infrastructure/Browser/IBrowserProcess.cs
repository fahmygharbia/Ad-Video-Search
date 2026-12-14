namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// One Chrome process, holding its sessions (design 5.2). The process is retired after a fixed
/// number of searches or a fixed age, and the pool closes it between searches, never mid-search.
/// </summary>
public interface IBrowserProcess : IAsyncDisposable
{
    DateTimeOffset StartedAt { get; }

    int SearchesServed { get; }

    bool IsClosed { get; }

    Task<IBrowserSession> CreateSessionAsync(CancellationToken ct);
}

/// <summary>How the pool obtains a process; the Playwright driver is the only implementation.</summary>
public interface IBrowserProcessFactory
{
    Task<IBrowserProcess> LaunchAsync(CancellationToken ct);
}
