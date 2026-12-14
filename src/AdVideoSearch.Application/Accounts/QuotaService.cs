using AdVideoSearch.Application.Billing;
using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// Step two of the search pipeline (design 6) and the same gate in front of every download: the
/// windows, the ramp and the in-flight caps, enforced on the server before any upstream work.
/// </summary>
/// <remarks>
/// The limits come from the plan the account is on, resolved on every request rather than cached, so
/// an administrator's edit changes what this gate enforces on the account's next call. The order of
/// the checks is deliberate: the concurrency slot is taken first, because it is the cheapest refusal
/// and the one that protects the sources; the windows are counted second, and counted even when the
/// answer comes from the cache, because the design's limit is a limit on searches, not on misses.
/// </remarks>
public sealed class QuotaService
{
    private readonly QuotaOptions _options;
    private readonly IPlanResolver _plans;
    private readonly IUsageLedger _ledger;
    private readonly ConcurrencyLimiter _slots;
    private readonly TimeProvider _clock;

    public QuotaService(QuotaOptions options, IPlanResolver plans, IUsageLedger ledger, ConcurrencyLimiter slots, TimeProvider clock)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _plans = plans ?? throw new ArgumentNullException(nameof(plans));
        _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
        _slots = slots ?? throw new ArgumentNullException(nameof(slots));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>The limits this account is held to right now, which the usage meter also shows.</summary>
    public async Task<QuotaLimits> LimitsForAsync(AccountContext account, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);

        var now = _clock.GetUtcNow();
        var effective = await _plans.ResolveAsync(account.Id, now, ct).ConfigureAwait(false);

        return QuotaPolicy.Limits(effective, now - account.CreatedAt, _options);
    }

    /// <summary>Counts one search, or refuses it without counting.</summary>
    public async Task<QuotaDecision> TryBeginSearchAsync(AccountContext account, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);

        var limits = await LimitsForAsync(account, ct).ConfigureAwait(false);
        var now = _clock.GetUtcNow();

        if (!_slots.TryAcquire(account.Id, UsageKind.Search, limits.ConcurrentSearches))
        {
            return QuotaDecision.Refuse(QuotaLimit.ConcurrentSearches, limits.ConcurrentSearches, TimeSpan.FromSeconds(2));
        }

        try
        {
            if (!await _ledger.TryConsumeSearchAsync(account.Id, UsageWindow.Hour, now, limits.SearchesPerHour, ct).ConfigureAwait(false))
            {
                _slots.Release(account.Id, UsageKind.Search);

                return QuotaDecision.Refuse(QuotaLimit.SearchesPerHour, limits.SearchesPerHour, NextHour(now) - now);
            }

            if (!await _ledger.TryConsumeSearchAsync(account.Id, UsageWindow.Day, now, limits.SearchesPerDay, ct).ConfigureAwait(false))
            {
                _slots.Release(account.Id, UsageKind.Search);

                return QuotaDecision.Refuse(QuotaLimit.SearchesPerDay, limits.SearchesPerDay, NextDay(now) - now);
            }
        }
        catch
        {
            _slots.Release(account.Id, UsageKind.Search);

            throw;
        }

        return QuotaDecision.Allow;
    }

    /// <summary>Gives the search slot back. The window counts stay spent: they are what the limit protects.</summary>
    public void EndSearch(AccountContext account)
    {
        ArgumentNullException.ThrowIfNull(account);

        _slots.Release(account.Id, UsageKind.Search);
    }

    /// <summary>
    /// Reserves <paramref name="count"/> downloads against today's allowance. A batch reserves its
    /// whole item count up front, so it cannot start and then run out half way.
    /// </summary>
    public async Task<QuotaDecision> TryReserveDownloadsAsync(AccountContext account, int count, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);

        var limits = await LimitsForAsync(account, ct).ConfigureAwait(false);
        var now = _clock.GetUtcNow();

        if (await _ledger.TryConsumeDownloadsAsync(account.Id, now, limits.DownloadsPerDay, count, ct).ConfigureAwait(false))
        {
            return QuotaDecision.Allow;
        }

        var used = await _ledger.ReadAsync(account.Id, now, ct).ConfigureAwait(false);

        return QuotaDecision.Refuse(
            QuotaLimit.DownloadsPerDay,
            limits.DownloadsPerDay,
            NextDay(now) - now,
            remaining: Math.Max(0, limits.DownloadsPerDay - used.DownloadsToday));
    }

    /// <summary>Gives back downloads that were reserved and never started.</summary>
    public Task RefundDownloadsAsync(AccountContext account, int count, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);

        return count <= 0
            ? Task.CompletedTask
            : _ledger.RefundDownloadsAsync(account.Id, _clock.GetUtcNow(), count, ct);
    }

    /// <summary>Takes one of the download slots the plan allows, or refuses because they are all in use.</summary>
    public async Task<QuotaDecision> TryBeginDownloadTransferAsync(AccountContext account, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);

        var limits = await LimitsForAsync(account, ct).ConfigureAwait(false);

        return _slots.TryAcquire(account.Id, UsageKind.Download, limits.ConcurrentDownloads)
            ? QuotaDecision.Allow
            : QuotaDecision.Refuse(QuotaLimit.ConcurrentDownloads, limits.ConcurrentDownloads, TimeSpan.FromSeconds(5));
    }

    public void EndDownloadTransfer(AccountContext account)
    {
        ArgumentNullException.ThrowIfNull(account);

        _slots.Release(account.Id, UsageKind.Download);
    }

    /// <summary>What the account page shows: used against the limits in force now.</summary>
    public async Task<UsageReport> UsageAsync(AccountContext account, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);

        var now = _clock.GetUtcNow();
        var usage = await _ledger.ReadAsync(account.Id, now, ct).ConfigureAwait(false);
        var limits = await LimitsForAsync(account, ct).ConfigureAwait(false);

        return new UsageReport(usage, limits, NextHour(now), NextDay(now));
    }

    /// <summary>The counters live on UTC windows: one clock, whatever the user's timezone.</summary>
    internal static DateTimeOffset NextHour(DateTimeOffset now) =>
        new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, 0, 0, TimeSpan.Zero).AddHours(1);

    internal static DateTimeOffset NextDay(DateTimeOffset now) =>
        new DateTimeOffset(now.Year, now.Month, now.Day, 0, 0, 0, TimeSpan.Zero).AddDays(1);
}

/// <summary>One account's usage, its limits and when each window renews.</summary>
public sealed record UsageReport(UsageSnapshot Usage, QuotaLimits Limits, DateTimeOffset HourRenewsAt, DateTimeOffset DayRenewsAt);
