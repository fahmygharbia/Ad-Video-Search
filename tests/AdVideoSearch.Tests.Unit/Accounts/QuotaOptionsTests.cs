using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Application.Billing;
using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Tests.Unit.Accounts;

/// <summary>
/// The quota rules that are the product's rather than a plan's: the in-flight caps, and the ramp that
/// halves a new free account's counters without touching them.
/// </summary>
public sealed class QuotaOptionsTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_design_values_are_the_ones_in_appendix_b()
    {
        var design = QuotaOptions.Design;

        Assert.Equal(1, design.ConcurrentSearches);
        Assert.Equal(2, design.ConcurrentDownloads);
        Assert.Equal(7, design.NewAccountRampDays);
    }

    [Fact]
    public void The_counters_come_from_the_plan_rather_than_from_configuration()
    {
        var effective = new EffectivePlan(StubPlanResolver.PlanWith(11, 22, 33), null, IsFallback: true, EffectivePlanRule.NoSubscription);

        var limits = QuotaPolicy.Limits(effective, TimeSpan.FromDays(30), QuotaOptions.Design);

        Assert.Equal(11, limits.SearchesPerHour);
        Assert.Equal(22, limits.SearchesPerDay);
        Assert.Equal(33, limits.DownloadsPerDay);
        Assert.Equal("free", limits.PlanCode);
    }

    [Fact]
    public void An_account_past_the_ramp_gets_the_full_numbers()
    {
        var effective = new EffectivePlan(StubPlanResolver.Free(), null, IsFallback: true, EffectivePlanRule.NoSubscription);

        var limits = QuotaPolicy.Limits(effective, TimeSpan.FromDays(7), QuotaOptions.Design);

        Assert.Equal(20, limits.SearchesPerHour);
        Assert.Equal(40, limits.SearchesPerDay);
        Assert.Equal(30, limits.DownloadsPerDay);
        Assert.False(limits.Ramped);
    }

    [Fact]
    public void A_new_free_account_gets_half_of_three_of_them()
    {
        var effective = new EffectivePlan(StubPlanResolver.Free(), null, IsFallback: true, EffectivePlanRule.NoSubscription);

        var limits = QuotaPolicy.Limits(effective, TimeSpan.FromDays(6.9), QuotaOptions.Design);

        Assert.Equal(10, limits.SearchesPerHour);
        Assert.Equal(20, limits.SearchesPerDay);
        Assert.Equal(15, limits.DownloadsPerDay);

        // Concurrency is already the floor: halving one search or two downloads would mean zero.
        Assert.Equal(1, limits.ConcurrentSearches);
        Assert.Equal(2, limits.ConcurrentDownloads);
        Assert.True(limits.Ramped);
    }

    [Fact]
    public void A_paid_plan_is_not_ramped_because_the_buyer_paid_for_what_it_says()
    {
        var paid = StubPlanResolver.PlanWith(60, 120, 90, free: false, code: "pro");
        var effective = new EffectivePlan(paid, null, IsFallback: false, FallbackReason: null);

        var limits = QuotaPolicy.Limits(effective, TimeSpan.FromHours(1), QuotaOptions.Design);

        Assert.Equal(60, limits.SearchesPerHour);
        Assert.Equal(120, limits.SearchesPerDay);
        Assert.Equal(90, limits.DownloadsPerDay);
        Assert.False(limits.Ramped);
        Assert.Equal("pro", limits.PlanCode);
    }

    [Fact]
    public void A_limit_of_one_halves_to_one_rather_than_to_zero()
    {
        var effective = new EffectivePlan(StubPlanResolver.PlanWith(1, 1, 1), null, IsFallback: true, EffectivePlanRule.NoSubscription);

        var limits = QuotaPolicy.Limits(effective, TimeSpan.FromHours(1), QuotaOptions.Design);

        Assert.Equal(1, limits.SearchesPerHour);
        Assert.Equal(1, limits.SearchesPerDay);
        Assert.Equal(1, limits.DownloadsPerDay);
    }

    [Fact]
    public void A_ramp_of_zero_days_means_no_ramp()
    {
        var effective = new EffectivePlan(StubPlanResolver.Free(), null, IsFallback: true, EffectivePlanRule.NoSubscription);
        var options = QuotaOptions.Design with { NewAccountRampDays = 0 };

        Assert.Equal(20, QuotaPolicy.Limits(effective, TimeSpan.Zero, options).SearchesPerHour);
    }

    [Fact]
    public async Task The_plan_in_force_is_read_on_every_call_rather_than_remembered()
    {
        var resolver = new StubPlanResolver(StubPlanResolver.PlanWith(20, 40, 30));
        var quota = new QuotaService(QuotaOptions.Design, resolver, new InMemoryUsageLedger(), new ConcurrencyLimiter(), new TestClock(Noon));
        var account = Account(Noon.AddDays(-30));

        Assert.Equal(20, (await quota.LimitsForAsync(account, TestContext.Current.CancellationToken)).SearchesPerHour);

        // An administrator edits the plan; the next call sees the new numbers.
        resolver.Plan = StubPlanResolver.PlanWith(2, 40, 30);

        Assert.Equal(2, (await quota.LimitsForAsync(account, TestContext.Current.CancellationToken)).SearchesPerHour);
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
