using AdVideoSearch.Api.Secrets;
using Microsoft.Extensions.Configuration;

namespace AdVideoSearch.Tests.Integration;

/// <summary>
/// The settings report. It exists so a missing setting is found before the product starts, so the two
/// things that must hold are that it names what is missing and that it never repeats a value.
/// </summary>
public sealed class SecretsCheckTests
{
    [Fact]
    public void It_names_the_missing_settings_and_never_prints_a_value()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Accounts"] = "Server=secret-host;Password=do-not-print-this",
            })
            .Build();

        var output = new StringWriter();

        var code = SecretsCheck.Run(configuration, output);

        Assert.Equal(1, code);
        Assert.Contains("ConnectionStrings:Accounts", output.ToString(), StringComparison.Ordinal);
        Assert.Contains("Accounts:IpHashPepper", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("do-not-print-this", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void It_passes_when_every_required_setting_is_set()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Accounts"] = "Server=secret-host;Password=do-not-print-this",
                ["Accounts:IpHashPepper"] = "a-pepper-long-enough-to-count",
                ["Accounts:PublicBaseUrl"] = "https://example.test/",
            })
            .Build();

        var output = new StringWriter();

        var code = SecretsCheck.Run(configuration, output);

        Assert.Equal(0, code);
        Assert.Contains("Every required setting is set.", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("do-not-print-this", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("a-pepper-long-enough-to-count", output.ToString(), StringComparison.Ordinal);
    }
}
