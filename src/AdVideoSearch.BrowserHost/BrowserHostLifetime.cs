using AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// The host's own lifecycle (design 5.2): start the RSS watchdog, take back sessions a dead client
/// left behind, and on the way out close every session and the browser so nothing keeps running.
/// </summary>
internal sealed class BrowserHostLifetime : BackgroundService
{
    private readonly BrowserPool _pool;
    private readonly BrowserSessionRegistry _registry;
    private readonly MemoryWatchdog _watchdog;
    private readonly BrowserOptions _options;
    private readonly IHostApplicationLifetime _lifetime;

    public BrowserHostLifetime(
        BrowserPool pool,
        BrowserSessionRegistry registry,
        MemoryWatchdog watchdog,
        BrowserOptions options,
        IHostApplicationLifetime lifetime)
    {
        _pool = pool;
        _registry = registry;
        _watchdog = watchdog;
        _options = options;
        _lifetime = lifetime;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _watchdog.OverCeiling += OnOverCeiling;
        _watchdog.Start();

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                await _registry.SweepAsync(_options.IdleSession).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown, not a fault.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _watchdog.OverCeiling -= OnOverCeiling;

        await _registry.ReleaseAllAsync().ConfigureAwait(false);
        await _pool.DisposeAsync().ConfigureAwait(false);
        await _watchdog.DisposeAsync().ConfigureAwait(false);

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    private void OnOverCeiling(object? sender, long bytes)
    {
        // Above the ceiling: stop accepting sessions, let the search in flight finish, then exit
        // so a supervisor restarts the host (design 5.2).
        _pool.BeginDrain();

        _ = Task.Run(async () =>
        {
            await _pool.WaitForIdleAsync(TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);

            Environment.ExitCode = 3;
            _lifetime.StopApplication();
        });
    }
}
