using AdVideoSearch.Infrastructure.Relay;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AdVideoSearch.Api;

/// <summary>
/// The readiness gate for the temp volume (design 8.4, criterion 6): until the startup sweep has
/// finished, <c>/health/ready</c> answers 503, so a crash cannot leave a file behind a service that
/// claims to be healthy.
/// </summary>
public sealed class TempRootReadinessCheck : IHealthCheck
{
    private readonly TempFileSweeper _sweeper;

    public TempRootReadinessCheck(TempFileSweeper sweeper) =>
        _sweeper = sweeper ?? throw new ArgumentNullException(nameof(sweeper));

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(
            _sweeper.StartupSweepCompleted
                ? HealthCheckResult.Healthy("The startup temp-file sweep has finished.")
                : HealthCheckResult.Unhealthy("The startup temp-file sweep has not finished."));
}

/// <summary>Runs the startup sweep off the startup path, then keeps the sweeper ticking every minute.</summary>
public sealed class TempFileSweeperService : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    private readonly TempFileSweeper _sweeper;
    private readonly ILogger<TempFileSweeperService> _logger;

    public TempFileSweeperService(TempFileSweeper sweeper, ILogger<TempFileSweeperService> logger)
    {
        _sweeper = sweeper ?? throw new ArgumentNullException(nameof(sweeper));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var recovered = _sweeper.StartupSweep();
        _logger.LogInformation("Startup temp-file sweep removed {Count} file(s).", recovered);

        using var timer = new PeriodicTimer(Tick);

        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
        {
            var expired = _sweeper.SweepExpired();
            var abandoned = _sweeper.SweepAbandoned();

            if (expired + abandoned > 0)
            {
                _logger.LogInformation(
                    "Temp-file sweep removed {Expired} expired and {Abandoned} abandoned file(s).",
                    expired,
                    abandoned);
            }
        }
    }
}
