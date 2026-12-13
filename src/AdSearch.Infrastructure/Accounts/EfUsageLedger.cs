using AdSearch.Application.Accounts;
using AdSearch.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdSearch.Infrastructure.Accounts;

/// <summary>
/// The quota counters, in one Postgres table instead of the design's Redis keys.
/// </summary>
/// <remarks>
/// The check and the increment are one statement, and the statement only updates the row when the
/// new total is still inside the cap. That is what makes the limit real under concurrency: two
/// requests that arrive together cannot both read 19 and both write 20.
/// </remarks>
public sealed class EfUsageLedger : IUsageLedger
{
    private readonly AccountsDbContext _db;

    public EfUsageLedger(AccountsDbContext db) => _db = db ?? throw new ArgumentNullException(nameof(db));

    public async Task<bool> TryConsumeSearchAsync(Guid userId, UsageWindow window, DateTimeOffset now, int cap, CancellationToken ct)
    {
        var start = WindowStart(window, now);
        var name = window.ToString();

        var affected = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO usage_counters (user_id, "window", window_start, searches, downloads)
             VALUES ({userId}, {name}, {start}, 1, 0)
             ON CONFLICT (user_id, "window", window_start)
             DO UPDATE SET searches = usage_counters.searches + 1
             WHERE usage_counters.searches < {cap}
             """,
            ct).ConfigureAwait(false);

        return affected == 1;
    }

    public async Task<bool> TryConsumeDownloadsAsync(Guid userId, DateTimeOffset now, int cap, int count, CancellationToken ct)
    {
        var start = WindowStart(UsageWindow.Day, now);
        var day = UsageWindow.Day.ToString();

        var affected = await _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             INSERT INTO usage_counters (user_id, "window", window_start, searches, downloads)
             VALUES ({userId}, {day}, {start}, 0, {count})
             ON CONFLICT (user_id, "window", window_start)
             DO UPDATE SET downloads = usage_counters.downloads + {count}
             WHERE usage_counters.downloads + {count} <= {cap}
             """,
            ct).ConfigureAwait(false);

        return affected == 1;
    }

    public async Task RefundDownloadsAsync(Guid userId, DateTimeOffset now, int count, CancellationToken ct)
    {
        var start = WindowStart(UsageWindow.Day, now);
        var day = UsageWindow.Day.ToString();

        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"""
             UPDATE usage_counters
             SET downloads = CASE WHEN downloads < {count} THEN 0 ELSE downloads - {count} END
             WHERE user_id = {userId} AND "window" = {day} AND window_start = {start}
             """,
            ct).ConfigureAwait(false);
    }

    public async Task<UsageSnapshot> ReadAsync(Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var hour = WindowStart(UsageWindow.Hour, now);
        var day = WindowStart(UsageWindow.Day, now);

        var rows = await _db.UsageCounters
            .AsNoTracking()
            .Where(row => row.UserId == userId
                && ((row.Window == UsageWindow.Hour && row.WindowStart == hour)
                    || (row.Window == UsageWindow.Day && row.WindowStart == day)))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var hourRow = rows.FirstOrDefault(row => row.Window is UsageWindow.Hour);
        var dayRow = rows.FirstOrDefault(row => row.Window is UsageWindow.Day);

        return new UsageSnapshot(hourRow?.Searches ?? 0, dayRow?.Searches ?? 0, dayRow?.Downloads ?? 0, hour, day);
    }

    /// <summary>Drops counters past their retention, so the table cannot grow forever.</summary>
    public async Task<int> PruneAsync(DateTimeOffset olderThan, CancellationToken ct) =>
        await _db.UsageCounters
            .Where(row => row.WindowStart < olderThan)
            .ExecuteDeleteAsync(ct)
            .ConfigureAwait(false);

    private static DateTimeOffset WindowStart(UsageWindow window, DateTimeOffset now) =>
        window switch
        {
            UsageWindow.Hour => new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero),
            UsageWindow.Day => new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero),
            _ => throw new ArgumentOutOfRangeException(nameof(window), window, "No window start for this window."),
        };
}
