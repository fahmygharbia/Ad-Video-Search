using System.Net;
using AdSearch.Relay;
using AdSearch.Tests.Integration.Accounts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace AdSearch.Tests.Integration;

public sealed class ApiStartupTests : IClassFixture<ApiStartupTests.Shipped>
{
    private readonly Shipped _factory;

    public ApiStartupTests(Shipped factory) => _factory = factory;

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_answer_healthy(string path)
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void The_shipped_configuration_carries_the_design_relay_values()
    {
        using var scope = _factory.Services.CreateScope();

        var relay = scope.ServiceProvider.GetRequiredService<IOptions<RelayOptions>>().Value;

        Assert.Equal("/var/lib/adsearch/tmp", relay.TempRoot);
        Assert.Equal(60, relay.MaxAgeMinutes);
        Assert.Equal(60, relay.AbandonSeconds);
        Assert.Equal(2_147_483_648, relay.PerUserMaxBytes);
        Assert.Equal(10_737_418_240, relay.GlobalMaxBytes);
    }

    [Fact]
    public void The_api_refuses_to_start_without_a_temp_root()
    {
        using var factory = _factory.WithWebHostBuilder(
            builder => builder.UseSetting("Relay:TempRoot", string.Empty));

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains(nameof(RelayOptions), Flatten(error), StringComparison.Ordinal);
    }

    [Fact]
    public void The_api_refuses_to_start_without_an_account_database()
    {
        using var factory = _factory.WithWebHostBuilder(
            builder => builder.UseSetting("ConnectionStrings:Accounts", string.Empty));

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("ConnectionStrings:Accounts", Flatten(error), StringComparison.Ordinal);
    }

    [Fact]
    public void The_api_refuses_to_start_in_production_without_a_pepper_for_the_address_hash()
    {
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("Accounts:IpHashPepper", string.Empty);
        });

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("IpHashPepper", Flatten(error), StringComparison.Ordinal);
    }

    private static string Flatten(Exception? error)
    {
        var messages = new List<string>();

        while (error is not null)
        {
            messages.Add(error.Message);
            error = error.InnerException;
        }

        return string.Join(" | ", messages);
    }

    /// <summary>The API with the shipped configuration, and only the account database supplied.</summary>
    public sealed class Shipped : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ArgumentNullException.ThrowIfNull(builder);

            builder.UseSetting("ConnectionStrings:Accounts", AccountsDatabase.ConnectionString);
        }
    }
}
