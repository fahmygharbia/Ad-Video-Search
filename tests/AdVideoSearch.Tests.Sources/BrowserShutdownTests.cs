using AdVideoSearch.Infrastructure.Browser;
using AdVideoSearch.Infrastructure.Sources.Meta;
using AdVideoSearch.Tests.Sources.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// Design 5.2's last promise: a clean shutdown leaves nothing running. A closed driver is not the
/// same as no Chrome, so this test watches the host's own profile: the processes must be visible
/// while the host runs (otherwise the test could not see a leak at all), and there must be none
/// left once the host has stopped.
/// </summary>
[Trait("Category", "Browser")]
[Collection("browser-host")]
public sealed class BrowserShutdownTests
{
    [Fact]
    public async Task Stopping_the_host_leaves_no_chrome_process_for_its_profile()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "The process guard is Linux-only, and so is the deployment (design 12).");

        using var server = new ChallengeFixtureServer(MetaDocuments.Small(2));

        var token = "shutdown-" + Guid.NewGuid().ToString("N");

        Environment.SetEnvironmentVariable("Browser__ProfileToken", token);
        Environment.SetEnvironmentVariable("Browser__PoolSize", "1");

        try
        {
            var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?>(StringComparer.Ordinal)
                    {
                        ["Browser:ProfileToken"] = token,
                        ["Browser:PoolSize"] = "1",
                        ["Browser:NavigationTimeoutSeconds"] = "20",
                    })));

            using (var http = factory.CreateClient())
            using (var host = new BrowserHostPool(http))
            {
                await using var lease = await host.AcquireAsync(TestContext.Current.CancellationToken);

                var document = await lease.Session.FetchAsync(
                    new BrowserRequest(server.LibraryUrl(), MetaEndpoints.RelaySearchKey),
                    TestContext.Current.CancellationToken);

                Assert.True(MetaRelayParser.TryParse(document.Html, out var page));
                Assert.Equal(2, page.Records.Count);

                // The leak has to be visible to be assertable: the profile is alive right now.
                Assert.True(
                    ChromeProcessGuard.Count(token) > 0,
                    "No Chrome process carried the profile token while the host was running, so this test could not see a leak.");
            }

            await factory.DisposeAsync();

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);

            while (DateTime.UtcNow < deadline && ChromeProcessGuard.Count(token) > 0)
            {
                await Task.Delay(100, TestContext.Current.CancellationToken);
            }

            Assert.Equal(0, ChromeProcessGuard.Count(token));
        }
        finally
        {
            Environment.SetEnvironmentVariable("Browser__ProfileToken", null);
            Environment.SetEnvironmentVariable("Browser__PoolSize", null);
            ChromeProcessGuard.Kill(token, TimeSpan.FromSeconds(2));
        }
    }
}
