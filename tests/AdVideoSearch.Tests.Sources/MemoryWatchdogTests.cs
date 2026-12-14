using AdVideoSearch.Infrastructure.Browser;
using AdVideoSearch.Tests.Sources.Support;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// The third wall (design 5.2): the host samples its own RSS, and above the ceiling it raises once,
/// stops taking sessions and exits. The sampler is injected so the test does not need a real
/// memory spike.
/// </summary>
public sealed class MemoryWatchdogTests
{
    [Fact]
    public void A_sample_over_the_ceiling_raises_once()
    {
        var raised = 0;
        long reported = 0;

        var watchdog = new MemoryWatchdog(
            new BrowserOptions { MemoryCeilingBytes = 268_435_456 },
            TimeProvider.System,
            () => 268_435_457);

        watchdog.OverCeiling += (_, bytes) =>
        {
            raised++;
            reported = bytes;
        };

        Assert.True(watchdog.Check());
        Assert.True(watchdog.Check());

        Assert.Equal(1, raised);
        Assert.Equal(268_435_457, reported);
        Assert.True(watchdog.HasRaised);
        Assert.Equal(268_435_457, watchdog.LastSampleBytes);
    }

    [Fact]
    public void A_sample_under_the_ceiling_is_quiet()
    {
        var raised = 0;

        var watchdog = new MemoryWatchdog(
            new BrowserOptions { MemoryCeilingBytes = 268_435_456 },
            TimeProvider.System,
            () => 1_000);

        watchdog.OverCeiling += (_, _) => raised++;

        Assert.False(watchdog.Check());
        Assert.Equal(0, raised);
        Assert.Equal(1_000, watchdog.LastSampleBytes);
    }

    [Fact]
    public async Task A_watchdog_that_raised_stops_the_pool_taking_work()
    {
        var options = new BrowserOptions { MemoryCeilingBytes = 268_435_456, PoolSize = 1 };
        var pool = new BrowserPool(new FakeBrowserProcessFactory(), options, TimeProvider.System);

        var watchdog = new MemoryWatchdog(options, TimeProvider.System, () => 268_435_457);
        watchdog.OverCeiling += (_, _) => pool.BeginDrain();

        Assert.True(watchdog.Check());

        var error = await Assert.ThrowsAsync<BrowserFaultException>(
            () => pool.AcquireAsync(TestContext.Current.CancellationToken));

        Assert.Equal(BrowserFault.ShutDown, error.Fault);

        await pool.DisposeAsync();
        await watchdog.DisposeAsync();
    }
}
