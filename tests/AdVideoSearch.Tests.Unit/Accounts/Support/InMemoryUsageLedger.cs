using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Tests.Unit.Accounts;

/// <summary>
/// The quota counters as the tests need them: the same contract as the Postgres ledger, in memory,
/// so the rule can be tested without a database. The real one is exercised against Postgres in
/// AdVideoSearch.Tests.Integration, including the concurrent case this one cannot prove.
/// </summary>
internal sealed class InMemoryUsageLedger : IUsageLedger
{
    private readonly Dictionary<(Guid User, UsageWindow Window, DateTimeOffset Start), (int Searches, int Downloads)> _counters = [];
    private readonly Lock _gate = new();

    public Task<bool> TryConsumeSearchAsync(Guid userId, UsageWindow window, DateTimeOffset now, int cap, CancellationToken ct)
    {
        lock (_gate)
        {
            var key = (userId, window, Start(window, now));
            var current = _counters.GetValueOrDefault(key);

            if (current.Searches >= cap)
            {
                return Task.FromResult(false);
            }

            _counters[key] = (current.Searches + 1, current.Downloads);

            return Task.FromResult(true);
        }
    }

    public Task<bool> TryConsumeDownloadsAsync(Guid userId, DateTimeOffset now, int cap, int count, CancellationToken ct)
    {
        lock (_gate)
        {
            var key = (userId, UsageWindow.Day, Start(UsageWindow.Day, now));
            var current = _counters.GetValueOrDefault(key);

            if (current.Downloads + count > cap)
            {
                return Task.FromResult(false);
            }

            _counters[key] = (current.Searches, current.Downloads + count);

            return Task.FromResult(true);
        }
    }

    public Task RefundDownloadsAsync(Guid userId, DateTimeOffset now, int count, CancellationToken ct)
    {
        lock (_gate)
        {
            var key = (userId, UsageWindow.Day, Start(UsageWindow.Day, now));
            var current = _counters.GetValueOrDefault(key);

            _counters[key] = (current.Searches, Math.Max(0, current.Downloads - count));
        }

        return Task.CompletedTask;
    }

    public Task<UsageSnapshot> ReadAsync(Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        lock (_gate)
        {
            var hour = Start(UsageWindow.Hour, now);
            var day = Start(UsageWindow.Day, now);
            var hourly = _counters.GetValueOrDefault((userId, UsageWindow.Hour, hour));
            var daily = _counters.GetValueOrDefault((userId, UsageWindow.Day, day));

            return Task.FromResult(new UsageSnapshot(hourly.Searches, daily.Searches, daily.Downloads, hour, day));
        }
    }

    private static DateTimeOffset Start(UsageWindow window, DateTimeOffset now) => window switch
    {
        UsageWindow.Hour => new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero),
        _ => new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero),
    };
}

/// <summary>A clock the test moves, so a window can roll and an account can age without waiting.</summary>
internal sealed class TestClock : TimeProvider
{
    private DateTimeOffset _now;

    public TestClock(DateTimeOffset now) => _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}
