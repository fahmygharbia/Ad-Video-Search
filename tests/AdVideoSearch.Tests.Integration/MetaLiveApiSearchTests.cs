using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AdVideoSearch.Tests.Integration;

/// <summary>
/// The claim the milestone rests on: a keyword search through POST /api/search returns real Meta
/// cards, with the browser host running as its own process. It needs network access to the Meta Ad
/// Library and a headless Chrome, so it is opt-in: set ADVIDEOSEARCH_LIVE_META=1 to run it.
/// </summary>
[Trait("Category", "Smoke")]
public sealed class MetaLiveApiSearchTests
{
    private const string EnableVariable = "ADVIDEOSEARCH_LIVE_META";

    [Fact]
    public async Task A_search_through_the_api_returns_real_meta_cards()
    {
        Assert.SkipWhen(
            Environment.GetEnvironmentVariable(EnableVariable) != "1",
            $"Live integration test: it needs the Meta Ad Library, the Meta CDN and a headless Chrome. Set {EnableVariable}=1 to run it.");

        var port = FreePort();
        using var host = StartBrowserHost(port);

        try
        {
            await WaitForHealthAsync(port);

            var tempRoot = Path.Combine(Path.GetTempPath(), "advideosearch-api-meta-live", Guid.NewGuid().ToString("N"));

            await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Relay:TempRoot", tempRoot);
                builder.UseSetting("Sources:Meta:Enabled", "true");
                builder.UseSetting("Sources:Meta:BrowserHostBaseAddress", $"http://127.0.0.1:{port}");
                builder.UseSetting("Search:PerSourceTimeoutSeconds", "60");
            });

            using var client = factory.CreateClient();

            using var response = await client.PostAsJsonAsync(
                "/api/search",
                new
                {
                    keyword = "nike",
                    country = "Egypt",
                    from = "2026-09-14",
                    to = "2026-12-13",
                    videoOnly = true,
                    resultsPerSource = 150,
                    sources = new[] { "Meta" },
                },
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            using var document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

            var cards = document.RootElement.GetProperty("cards");

            Assert.True(cards.GetArrayLength() > 0, "a real search must return cards");

            foreach (var card in cards.EnumerateArray())
            {
                Assert.Equal("Meta", card.GetProperty("source").GetString());
                Assert.StartsWith("meta:", card.GetProperty("internalKey").GetString(), StringComparison.Ordinal);
                Assert.True(card.GetProperty("downloadable").GetBoolean());
                Assert.StartsWith("https://www.facebook.com/ads/library/", card.GetProperty("sourceUrl").GetString(), StringComparison.Ordinal);
            }

            var source = document.RootElement.GetProperty("sources").EnumerateArray().Single();

            Assert.Equal("Meta", source.GetProperty("source").GetString());
            Assert.Equal("Ok", source.GetProperty("state").GetString());
            Assert.Equal(cards.GetArrayLength(), source.GetProperty("returned").GetInt32());
            Assert.True(source.GetProperty("totalAvailable").GetInt32() > cards.GetArrayLength());
        }
        finally
        {
            Stop(host);
        }
    }

    private static Process StartBrowserHost(int port)
    {
        var dll = Path.Combine(
            RepositoryRoot.Path,
            "src",
            "AdVideoSearch.BrowserHost",
            "bin",
            "Debug",
            "net10.0",
            "AdVideoSearch.BrowserHost.dll");

        Assert.True(File.Exists(dll), $"The browser host must be built before this test runs: {dll}");

        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (var argument in new[]
        {
            dll,
            "--Host:Port=" + port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--Browser:PoolSize=1",
            "--Browser:NavigationTimeoutSeconds=20",
        })
        {
            start.ArgumentList.Add(argument);
        }

        var process = Process.Start(start) ?? throw new InvalidOperationException("The browser host did not start.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        return process;
    }

    private static async Task WaitForHealthAsync(int port)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };

        for (var attempt = 0; attempt < 60; attempt++)
        {
            try
            {
                using var response = await http.GetAsync(
                    new Uri($"http://127.0.0.1:{port}/health"),
                    TestContext.Current.CancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    return;
                }
            }
            catch (HttpRequestException)
            {
                // Not listening yet.
            }

            await Task.Delay(250, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("The browser host never answered /health.");
    }

    private static void Stop(Process host)
    {
        try
        {
            if (!host.HasExited)
            {
                host.Kill(entireProcessTree: true);
                host.WaitForExit(10_000);
            }
        }
        finally
        {
            host.Dispose();
        }
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        return port;
    }
}
