namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// One browser session: a Playwright context with its cookies, which is what makes a second
/// search skip the challenge (measured, design 5.1). A session serves one fetch at a time and is
/// retired after a fixed number of searches or a fixed age.
/// </summary>
public interface IBrowserSession
{
    string SessionId { get; }

    int SearchesUsed { get; }

    /// <summary>False once the underlying context is gone, so the pool builds a new one.</summary>
    bool IsUsable { get; }

    Task<BrowserDocument> FetchAsync(BrowserRequest request, CancellationToken ct);
}

/// <summary>A session borrowed from the pool. Disposing it hands the session back.</summary>
public interface IBrowserSessionLease : IAsyncDisposable
{
    IBrowserSession Session { get; }
}

/// <summary>
/// The one door to a browser (design 5.1, step 1). A search that finds both sessions busy queues
/// here; it never opens a third browser.
/// </summary>
public interface IBrowserSessionPool
{
    Task<IBrowserSessionLease> AcquireAsync(CancellationToken ct);
}
