using AdVideoSearch.Infrastructure.Browser;
using AdVideoSearch.Tests.Sources.Support;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// The pool's own behaviour (design 5.2, 14 decision 4): two slots, a queue rather than a third
/// browser, retirement at the search budget, and a lease that is always accounted for.
/// </summary>
public sealed class BrowserPoolTests
{
    [Fact]
    public async Task Two_slots_serve_six_searches_and_never_open_a_third_browser()
    {
        var factory = new FakeBrowserProcessFactory { Hold = TimeSpan.FromMilliseconds(120) };

        await using var pool = new BrowserPool(factory, Options(poolSize: 2), TimeProvider.System);

        var searches = Enumerable.Range(0, 6).Select(_ => SearchAsync(pool)).ToArray();

        await Task.WhenAll(searches);

        Assert.Equal(2, factory.SessionsCreated);
        Assert.Equal(1, factory.ProcessesLaunched);
        Assert.Equal(2, factory.PeakConcurrentFetches);
        Assert.Equal(6, pool.Snapshot().SearchesServed);
        Assert.Equal(0, pool.Snapshot().Waits);
    }

    [Fact]
    public async Task A_search_that_cannot_get_a_session_is_told_the_pool_is_busy()
    {
        var factory = new FakeBrowserProcessFactory { Hold = TimeSpan.FromSeconds(5) };

        await using var pool = new BrowserPool(
            factory,
            Options(poolSize: 1, leaseTimeoutSeconds: 1),
            TimeProvider.System);

        await using var held = await pool.AcquireAsync(TestContext.Current.CancellationToken);

        var error = await Assert.ThrowsAsync<BrowserFaultException>(
            () => pool.AcquireAsync(TestContext.Current.CancellationToken));

        Assert.Equal(BrowserFault.Busy, error.Fault);
        Assert.Equal(1, pool.Snapshot().Waits);
        Assert.Equal(1, factory.SessionsCreated);
    }

    [Fact]
    public async Task A_session_is_retired_at_its_search_budget_and_the_next_lease_gets_a_new_one()
    {
        var factory = new FakeBrowserProcessFactory { Hold = TimeSpan.Zero };

        await using var pool = new BrowserPool(
            factory,
            Options(poolSize: 1, sessionMaxSearches: 2),
            TimeProvider.System);

        var ids = new List<string>();

        for (var search = 0; search < 5; search++)
        {
            await using var lease = await pool.AcquireAsync(TestContext.Current.CancellationToken);
            ids.Add(lease.Session.SessionId);
            await lease.Session.FetchAsync(Request(), TestContext.Current.CancellationToken);
        }

        // Five searches at two per session: three sessions, two retirements, one browser process.
        Assert.Equal(3, factory.SessionsCreated);
        Assert.Equal(3, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(2, pool.Snapshot().SessionsRetired);
        Assert.Equal(1, factory.ProcessesLaunched);
    }

    [Fact]
    public async Task A_draining_pool_takes_no_new_sessions()
    {
        await using var pool = new BrowserPool(new FakeBrowserProcessFactory(), Options(poolSize: 2), TimeProvider.System);

        pool.BeginDrain();

        var error = await Assert.ThrowsAsync<BrowserFaultException>(
            () => pool.AcquireAsync(TestContext.Current.CancellationToken));

        Assert.Equal(BrowserFault.ShutDown, error.Fault);
        Assert.True(pool.Snapshot().Draining);
    }

    [Fact]
    public async Task Disposing_the_pool_leaves_no_session_behind()
    {
        var factory = new FakeBrowserProcessFactory();

        var pool = new BrowserPool(factory, Options(poolSize: 2), TimeProvider.System);

        await using (var lease = await pool.AcquireAsync(TestContext.Current.CancellationToken))
        {
            await lease.Session.FetchAsync(Request(), TestContext.Current.CancellationToken);
        }

        await pool.DisposeAsync();

        Assert.Equal(1, pool.Snapshot().SessionsRetired);
        Assert.Equal(0, pool.Snapshot().SessionsLive);
    }

    [Fact]
    public void The_defaults_are_the_designs_numbers()
    {
        // Design 5.2: two slots, 20 searches or 10 minutes per session, 100 searches or 90 minutes
        // per process, a 1.5 GB ceiling sampled every 10 seconds, an 8-second challenge window.
        var options = new BrowserOptions();

        Assert.Equal(2, options.PoolSize);
        Assert.Equal(20, options.SessionMaxSearches);
        Assert.Equal(10, options.SessionMaxAgeMinutes);
        Assert.Equal(100, options.ProcessMaxSearches);
        Assert.Equal(90, options.ProcessMaxAgeMinutes);
        Assert.Equal(1_610_612_736, options.MemoryCeilingBytes);
        Assert.Equal(10, options.MemorySampleSeconds);
        Assert.Equal(8, options.ChallengeTimeoutSeconds);
        Assert.Equal(15, options.LeaseTimeoutSeconds);
    }

    [Fact]
    public void Bad_options_fail_at_startup_naming_the_key()
    {
        var options = new BrowserOptions { PoolSize = 0 };

        var error = Assert.Throws<InvalidOperationException>(options.Validate);

        Assert.Contains("Browser:PoolSize", error.Message, StringComparison.Ordinal);
    }

    private static BrowserOptions Options(
        int poolSize = 2,
        int sessionMaxSearches = 20,
        int leaseTimeoutSeconds = 15) =>
        new()
        {
            PoolSize = poolSize,
            SessionMaxSearches = sessionMaxSearches,
            ProcessMaxSearches = 100,
            LeaseTimeoutSeconds = leaseTimeoutSeconds,
        };

    private static BrowserRequest Request() => new(new Uri("https://example.test/ads/library/?q=nike"));

    private static async Task SearchAsync(IBrowserSessionPool pool)
    {
        await using var lease = await pool.AcquireAsync(TestContext.Current.CancellationToken);

        await lease.Session.FetchAsync(Request(), TestContext.Current.CancellationToken);
    }
}
