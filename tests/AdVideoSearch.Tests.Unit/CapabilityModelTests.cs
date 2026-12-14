using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Tests.Unit;

public sealed class CapabilityModelTests
{
    private static readonly SourceRateProfile Rate = new(1, 4, 8_000);

    private static SourceCapabilities Capabilities(int maxRecordsPerFetch) => new(
        SourceId.Google,
        SourceSurface.TransparencyCenter,
        "Google",
        supportsKeyword: true,
        supportsCountry: true,
        supportsDateRangePush: true,
        supportsPaging: true,
        maxRecordsPerFetch,
        new Dictionary<AdField, FieldAvailability> { [AdField.LastShown] = FieldAvailability.Present },
        MediaAvailability.PreviewOnly,
        Rate);

    [Fact]
    public void A_source_must_return_at_least_one_record_per_fetch()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Capabilities(0));

        Assert.Equal("maxRecordsPerFetch", error.ParamName);
    }

    [Fact]
    public void A_source_must_have_a_display_name()
    {
        Assert.Throws<ArgumentException>(() => new SourceCapabilities(
            SourceId.Meta,
            SourceSurface.AdLibrary,
            "  ",
            supportsKeyword: true,
            supportsCountry: true,
            supportsDateRangePush: false,
            supportsPaging: false,
            30,
            new Dictionary<AdField, FieldAvailability>(),
            MediaAvailability.DirectFile,
            Rate));
    }

    [Fact]
    public void Capabilities_carry_the_field_map_they_were_given()
    {
        var capabilities = Capabilities(40);

        Assert.Equal(FieldAvailability.Present, capabilities.Fields[AdField.LastShown]);
        Assert.Equal(MediaAvailability.PreviewOnly, capabilities.Media);
    }

    [Fact]
    public void A_media_descriptor_requires_an_absolute_url()
    {
        Assert.Throws<ArgumentException>(
            () => new MediaDescriptor(new Uri("/media/1.mp4", UriKind.Relative), "video/mp4", true, null));
    }

    [Fact]
    public void A_media_descriptor_requires_a_content_type()
    {
        Assert.Throws<ArgumentException>(
            () => new MediaDescriptor(new Uri("https://cdn.example.com/1.mp4"), " ", true, null));
    }

    [Fact]
    public void A_rate_profile_rejects_a_zero_refill_rate()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SourceRateProfile(0, 4, 8_000));
    }

    [Fact]
    public void An_engagement_range_rejects_an_inverted_band()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new EngagementRange(5_000, 1_000));
    }

    [Fact]
    public void An_ad_ref_requires_its_internal_key()
    {
        Assert.Throws<ArgumentException>(() => new AdRef(SourceId.TikTok, SourceSurface.CreativeCenter, " "));
    }
}
