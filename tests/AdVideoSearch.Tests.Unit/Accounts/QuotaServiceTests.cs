using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Tests.Unit.Accounts;

/// <summary>
/// The quota rules (design 6 step 2, design 7.3, PRD 10.2): the windows, the ramp and the in-flight
/// caps, each with the refusal it produces. The numbers come from a plan, because that is where the
/// product keeps them now.
/// </summary>
public sealed class QuotaServiceTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private static readonly PlanQuota Shipped = new(20, 40, 30);

    [Fact]
    public async Task The_hourly_window_refuses_one_past_its_cap_and_says_when_it_renews()
    {
        var (quota, account, _) = Build(Shipped, agedDays: 30);

        for (var attempt = 0; attempt < Shipped.SearchesPerHour; attempt++)
        {
            var allowed = await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken);

            Assert.True(allowed.Allowed, $"search {attempt + 1} of {Shipped.SearchesPerHour}");
            quota.EndSearch(account);
        }

        var refused = await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken);

        Assert.False(refused.Allowed);
        Assert.Equal(QuotaLimit.SearchesPerHour, refused.Limit);
        Assert.Equal(20, refused.Cap);
        Assert.True(refused.RetryAfter > TimeSpan.Zero);

        var refusal = QuotaRefusal.Describe(refused);

        Assert.Equal("quota.searches_per_hour", refusal.Code);
        Assert.Equal(20, refusal.Values["cap"]);
        Assert.Contains("20 searches for this hour", refusal.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_daily_window_refuses_one_past_its_cap()
    {
        var (quota, account, _) = Build(Shipped with { SearchesPerHour = 1_000 }, agedDays: 30);

        for (var attempt = 0; attempt < Shipped.SearchesPerDay; attempt++)
        {
            Assert.True((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);
            quota.EndSearch(account);
        }

        var refused = await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken);

        Assert.False(refused.Allowed);
        Assert.Equal(QuotaLimit.SearchesPerDay, refused.Limit);
        Assert.Contains("40 searches for today", QuotaRefusal.Describe(refused).Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_search_while_one_is_running_is_refused_and_allowed_once_it_ends()
    {
        var (quota, account, _) = Build(Shipped, agedDays: 30);

        Assert.True((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);

        var refused = await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken);

        Assert.False(refused.Allowed);
        Assert.Equal(QuotaLimit.ConcurrentSearches, refused.Limit);
        Assert.Contains("one search at a time", QuotaRefusal.Describe(refused).Detail, StringComparison.Ordinal);

        quota.EndSearch(account);

        Assert.True((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);
    }

    [Fact]
    public async Task A_refused_concurrent_search_does_not_spend_a_window()
    {
        var (quota, account, _) = Build(Shipped with { SearchesPerHour = 2 }, agedDays: 30);

        Assert.True((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);
        Assert.False((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);

        quota.EndSearch(account);

        // Two searches were allowed in total, which is the cap: the refused one did not count.
        Assert.True((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);
        quota.EndSearch(account);

        var third = await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken);

        Assert.False(third.Allowed);
        Assert.Equal(QuotaLimit.SearchesPerHour, third.Limit);
    }

    [Fact]
    public async Task A_batch_reserves_every_item_and_is_refused_with_the_number_left()
    {
        var (quota, account, _) = Build(Shipped, agedDays: 30);

        Assert.True((await quota.TryReserveDownloadsAsync(account, 25, TestContext.Current.CancellationToken)).Allowed);

        var refused = await quota.TryReserveDownloadsAsync(account, 10, TestContext.Current.CancellationToken);

        Assert.False(refused.Allowed);
        Assert.Equal(QuotaLimit.DownloadsPerDay, refused.Limit);
        Assert.Equal(5, refused.Remaining);

        var refusal = QuotaRefusal.DescribeBatch(refused, 10);

        Assert.Equal("quota.downloads_per_day", refusal.Code);
        Assert.Equal(10, refusal.Values["requested"]);
        Assert.Equal(5, refusal.Values["remaining"]);
        Assert.Contains("needs 10 downloads and you have 5 left", refusal.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refund_gives_back_downloads_that_never_started()
    {
        var (quota, account, _) = Build(Shipped, agedDays: 30);

        Assert.True((await quota.TryReserveDownloadsAsync(account, 30, TestContext.Current.CancellationToken)).Allowed);
        Assert.False((await quota.TryReserveDownloadsAsync(account, 1, TestContext.Current.CancellationToken)).Allowed);

        await quota.RefundDownloadsAsync(account, 4, TestContext.Current.CancellationToken);

        Assert.True((await quota.TryReserveDownloadsAsync(account, 4, TestContext.Current.CancellationToken)).Allowed);
        Assert.False((await quota.TryReserveDownloadsAsync(account, 1, TestContext.Current.CancellationToken)).Allowed);
    }

    [Fact]
    public async Task A_third_download_in_flight_is_refused()
    {
        var (quota, account, _) = Build(Shipped, agedDays: 30);

        Assert.True((await quota.TryBeginDownloadTransferAsync(account, TestContext.Current.CancellationToken)).Allowed);
        Assert.True((await quota.TryBeginDownloadTransferAsync(account, TestContext.Current.CancellationToken)).Allowed);

        var refused = await quota.TryBeginDownloadTransferAsync(account, TestContext.Current.CancellationToken);

        Assert.False(refused.Allowed);
        Assert.Equal(QuotaLimit.ConcurrentDownloads, refused.Limit);
        Assert.Contains("2 downloads running", QuotaRefusal.Describe(refused).Detail, StringComparison.Ordinal);

        quota.EndDownloadTransfer(account);

        Assert.True((await quota.TryBeginDownloadTransferAsync(account, TestContext.Current.CancellationToken)).Allowed);
    }

    [Fact]
    public async Task A_new_free_account_gets_half_the_limits_until_the_ramp_ends()
    {
        var clock = new TestClock(Noon);
        var quota = new QuotaService(QuotaOptions.Design, new StubPlanResolver(StubPlanResolver.Free()), new InMemoryUsageLedger(), new ConcurrencyLimiter(), clock);
        var account = Account(createdAt: Noon.AddDays(-1));

        var ramping = await quota.LimitsForAsync(account, TestContext.Current.CancellationToken);

        Assert.Equal(10, ramping.SearchesPerHour);
        Assert.Equal(20, ramping.SearchesPerDay);
        Assert.Equal(15, ramping.DownloadsPerDay);
        Assert.Equal(1, ramping.ConcurrentSearches);
        Assert.Equal(2, ramping.ConcurrentDownloads);

        for (var attempt = 0; attempt < 10; attempt++)
        {
            Assert.True((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);
            quota.EndSearch(account);
        }

        var refused = await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken);

        Assert.False(refused.Allowed);
        Assert.Equal(QuotaLimit.SearchesPerHour, refused.Limit);
        Assert.Contains("10 searches for this hour", QuotaRefusal.Describe(refused).Detail, StringComparison.Ordinal);

        // Seven days after registration the full numbers apply.
        clock.Advance(TimeSpan.FromDays(7));

        Assert.Equal(20, (await quota.LimitsForAsync(account, TestContext.Current.CancellationToken)).SearchesPerHour);
        Assert.True((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);
    }

    [Fact]
    public async Task A_usage_report_carries_the_counters_and_the_limits_in_force()
    {
        var (quota, account, _) = Build(Shipped, agedDays: 30);

        var report = await quota.UsageAsync(account, TestContext.Current.CancellationToken);

        Assert.Equal(0, report.Usage.SearchesThisHour);
        Assert.Equal(20, report.Limits.SearchesPerHour);
        Assert.Equal(40, report.Limits.SearchesPerDay);
        Assert.Equal(30, report.Limits.DownloadsPerDay);
        Assert.Equal("free", report.Limits.PlanCode);
        Assert.Equal(Noon.AddHours(1), report.HourRenewsAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 14, 0, 0, 0, TimeSpan.Zero), report.DayRenewsAt);
    }

    [Fact]
    public async Task The_windows_roll_with_the_clock()
    {
        var clock = new TestClock(Noon);
        var quota = new QuotaService(
            QuotaOptions.Design,
            new StubPlanResolver(StubPlanResolver.PlanWith(1, 2, 30)),
            new InMemoryUsageLedger(),
            new ConcurrencyLimiter(),
            clock);
        var account = Account(createdAt: Noon.AddDays(-30));

        Assert.True((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);
        quota.EndSearch(account);
        Assert.False((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);

        clock.Advance(TimeSpan.FromHours(1));

        Assert.True((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);
        quota.EndSearch(account);

        // Two searches today is the daily cap, whatever the hour window says.
        Assert.False((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);

        clock.Advance(TimeSpan.FromDays(1));

        Assert.True((await quota.TryBeginSearchAsync(account, TestContext.Current.CancellationToken)).Allowed);
    }

    private static (QuotaService Quota, AccountContext Account, StubPlanResolver Plans) Build(PlanQuota plan, int agedDays)
    {
        var clock = new TestClock(Noon);
        var plans = new StubPlanResolver(StubPlanResolver.PlanWith(plan.SearchesPerHour, plan.SearchesPerDay, plan.DownloadsPerDay));
        var quota = new QuotaService(QuotaOptions.Design, plans, new InMemoryUsageLedger(), new ConcurrencyLimiter(), clock);

        return (quota, Account(Noon.AddDays(-agedDays)), plans);
    }

    private static AccountContext Account(DateTimeOffset createdAt) => new(
        Guid.Parse("11111111-1111-1111-1111-111111111111"),
        "buyer@example.com",
        AccountRole.User,
        AccountStatus.Active,
        "Egypt",
        createdAt,
        EmailVerified: true);
}
