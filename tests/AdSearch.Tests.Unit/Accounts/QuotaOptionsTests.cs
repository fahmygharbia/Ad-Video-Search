using AdSearch.Application.Accounts;

namespace AdSearch.Tests.Unit.Accounts;

/// <summary>
/// The numbers themselves: the design's starting values, and the ramp that halves three of them
/// for a new account without touching the in-flight caps.
/// </summary>
public sealed class QuotaOptionsTests
{
    [Fact]
    public void The_design_values_are_the_ones_in_appendix_b()
    {
        var design = QuotaOptions.Design;

        Assert.Equal(20, design.SearchesPerHour);
        Assert.Equal(40, design.SearchesPerDay);
        Assert.Equal(1, design.ConcurrentSearches);
        Assert.Equal(30, design.DownloadsPerDay);
        Assert.Equal(2, design.ConcurrentDownloads);
        Assert.Equal(7, design.NewAccountRampDays);
    }

    [Fact]
    public void An_account_past_the_ramp_gets_the_full_numbers()
    {
        var limits = QuotaOptions.Design.ForAccount(TimeSpan.FromDays(7));

        Assert.Equal(20, limits.SearchesPerHour);
        Assert.Equal(40, limits.SearchesPerDay);
        Assert.Equal(30, limits.DownloadsPerDay);
    }

    [Fact]
    public void An_account_inside_the_ramp_gets_half_of_three_of_them()
    {
        var limits = QuotaOptions.Design.ForAccount(TimeSpan.FromDays(6.9));

        Assert.Equal(10, limits.SearchesPerHour);
        Assert.Equal(20, limits.SearchesPerDay);
        Assert.Equal(15, limits.DownloadsPerDay);

        // Concurrency is already the floor: halving one search or two downloads would mean zero.
        Assert.Equal(1, limits.ConcurrentSearches);
        Assert.Equal(2, limits.ConcurrentDownloads);
    }

    [Fact]
    public void A_limit_of_one_halves_to_one_rather_than_to_zero()
    {
        var options = new QuotaOptions(1, 1, 1, 1, 1, 7);

        var limits = options.ForAccount(TimeSpan.FromHours(1));

        Assert.Equal(1, limits.SearchesPerHour);
        Assert.Equal(1, limits.SearchesPerDay);
        Assert.Equal(1, limits.DownloadsPerDay);
    }

    [Fact]
    public void A_ramp_of_zero_days_means_no_ramp()
    {
        var options = QuotaOptions.Design with { NewAccountRampDays = 0 };

        Assert.Equal(20, options.ForAccount(TimeSpan.Zero).SearchesPerHour);
    }
}
