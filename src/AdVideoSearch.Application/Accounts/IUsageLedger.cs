using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// The quota counters (design 9.2's <c>quota:{userId}:{window}</c> keys). This build keeps them in
/// Postgres instead of Redis, in one table, because the count has to survive a restart and because
/// the conditional increment is the enforcement: a counter that can be read and then written by two
/// requests at once is not a limit.
/// </summary>
public interface IUsageLedger
{
    /// <summary>
    /// Counts one search against a window, or refuses without counting when the window is spent.
    /// The check and the increment are one statement.
    /// </summary>
    Task<bool> TryConsumeSearchAsync(Guid userId, UsageWindow window, DateTimeOffset now, int cap, CancellationToken ct);

    /// <summary>Counts <paramref name="count"/> downloads, or refuses the whole reservation.</summary>
    Task<bool> TryConsumeDownloadsAsync(Guid userId, DateTimeOffset now, int cap, int count, CancellationToken ct);

    /// <summary>Gives back downloads that were reserved and never started.</summary>
    Task RefundDownloadsAsync(Guid userId, DateTimeOffset now, int count, CancellationToken ct);

    Task<UsageSnapshot> ReadAsync(Guid userId, DateTimeOffset now, CancellationToken ct);
}
