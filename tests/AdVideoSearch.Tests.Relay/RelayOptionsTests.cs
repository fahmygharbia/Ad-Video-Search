using System.ComponentModel.DataAnnotations;
using AdVideoSearch.Infrastructure.Relay;

namespace AdVideoSearch.Tests.Relay;

public sealed class RelayOptionsTests
{
    private static IReadOnlyList<ValidationResult> Validate(RelayOptions options)
    {
        var results = new List<ValidationResult>();

        Validator.TryValidateObject(options, new ValidationContext(options), results, validateAllProperties: true);

        return results;
    }

    private static RelayOptions DesignValues() => new()
    {
        TempRoot = "/var/lib/advideosearch/tmp",
        MaxAgeMinutes = 60,
        AbandonSeconds = 60,
        PerUserMaxBytes = 2_147_483_648,
        GlobalMaxBytes = 10_737_418_240,
    };

    [Fact]
    public void The_design_values_are_accepted()
    {
        Assert.Empty(Validate(DesignValues()));
    }

    [Fact]
    public void A_missing_temp_root_is_rejected()
    {
        var options = DesignValues();
        options.TempRoot = string.Empty;

        Assert.Contains(Validate(options), result => result.MemberNames.Contains(nameof(RelayOptions.TempRoot)));
    }

    [Fact]
    public void An_unset_configuration_is_rejected_in_every_key()
    {
        var results = Validate(new RelayOptions());

        Assert.Equal(5, results.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1441)]
    public void The_maximum_age_stays_inside_its_window(int minutes)
    {
        var options = DesignValues();
        options.MaxAgeMinutes = minutes;

        Assert.Contains(Validate(options), result => result.MemberNames.Contains(nameof(RelayOptions.MaxAgeMinutes)));
    }

    [Fact]
    public void A_zero_byte_cap_is_rejected()
    {
        var options = DesignValues();
        options.GlobalMaxBytes = 0;

        Assert.Contains(Validate(options), result => result.MemberNames.Contains(nameof(RelayOptions.GlobalMaxBytes)));
    }
}
