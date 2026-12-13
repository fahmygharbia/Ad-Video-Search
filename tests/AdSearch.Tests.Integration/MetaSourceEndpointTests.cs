using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdSearch.Tests.Integration.Accounts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AdSearch.Tests.Integration;

/// <summary>
/// The Meta source as the API reports it (design 6, step 3; design 4.3): the capability JSON the
/// UI renders from, and what a search says when the browser host is not there. No network, no
/// browser: this is the wiring, proved deterministically.
/// </summary>
public sealed class MetaSourceEndpointTests
{
    [Fact]
    public async Task The_sources_endpoint_tells_the_truth_about_meta()
    {
        using var factory = Factory(closedBrowserHostPort: 1);
        var account = await AccountClient.RegisterAsync(factory);

        using var response = await account.Http.GetAsync(new Uri("/api/sources", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var meta = document.RootElement
            .EnumerateArray()
            .Single(source => string.Equals(source.GetProperty("source").GetString(), "Meta", StringComparison.Ordinal));

        Assert.Equal("AdLibrary", meta.GetProperty("surface").GetString());
        Assert.True(meta.GetProperty("supportsKeyword").GetBoolean());
        Assert.True(meta.GetProperty("supportsCountry").GetBoolean());
        Assert.False(meta.GetProperty("supportsDateRangePush").GetBoolean());

        // The measured one-page cap, declared rather than discovered by a user.
        Assert.False(meta.GetProperty("supportsPaging").GetBoolean());
        Assert.Equal(30, meta.GetProperty("maxRecordsPerFetch").GetInt32());
        Assert.Equal("DirectFile", meta.GetProperty("media").GetString());
    }

    [Fact]
    public async Task A_meta_search_says_why_when_the_browser_host_is_down()
    {
        using var factory = Factory(closedBrowserHostPort: 1);
        var account = await AccountClient.RegisterAsync(factory);

        using var response = await account.Http.PostAsJsonAsync(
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

        var source = document.RootElement.GetProperty("sources").EnumerateArray().Single();

        Assert.Equal("Meta", source.GetProperty("source").GetString());

        // A source that returned nothing is never rendered as "no results": it carries a state and
        // a reason (design 6, "Partial results").
        Assert.Contains(source.GetProperty("state").GetString(), new[] { "Failed", "Partial" }, StringComparer.Ordinal);
        Assert.False(string.IsNullOrWhiteSpace(source.GetProperty("reason").GetString()));
        Assert.Equal(0, document.RootElement.GetProperty("cards").GetArrayLength());
    }

    /// <summary>
    /// The API with the Meta source pointed at a port nothing listens on, so a search that reaches
    /// for a browser fails fast and deterministically.
    /// </summary>
    private static WebApplicationFactory<Program> Factory(int closedBrowserHostPort)
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), "adsearch-api-meta-tests", Guid.NewGuid().ToString("N"));

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Relay:TempRoot", tempRoot);
            builder.UseSetting("ConnectionStrings:Accounts", AccountsDatabase.ConnectionString);
            builder.UseSetting("Sources:Meta:Enabled", "true");
            builder.UseSetting("Sources:Meta:BrowserHostBaseAddress", $"http://127.0.0.1:{closedBrowserHostPort}");
        });
    }
}
