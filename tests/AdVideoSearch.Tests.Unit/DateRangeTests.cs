using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Tests.Unit;

public sealed class DateRangeTests
{
    [Fact]
    public void Rejects_a_range_whose_end_precedes_its_start()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(
            () => new DateRange(new DateOnly(2026, 3, 2), new DateOnly(2026, 3, 1)));

        Assert.Equal("to", error.ParamName);
    }

    [Fact]
    public void Accepts_a_single_day_range()
    {
        var day = new DateOnly(2026, 3, 1);

        var range = new DateRange(day, day);

        Assert.Equal(day, range.From);
        Assert.Equal(day, range.To);
    }

    [Fact]
    public void Two_ranges_with_the_same_bounds_are_equal()
    {
        var left = new DateRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1));
        var right = new DateRange(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1));

        Assert.Equal(left, right);
    }
}
