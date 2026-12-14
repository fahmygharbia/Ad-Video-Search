using System.Net.Http.Json;
using AdVideoSearch.Infrastructure.Browser;
using AdVideoSearch.Infrastructure.Sources.Meta;
using AdVideoSearch.Tests.Sources.Support;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace AdVideoSearch.Tests.Sources;

/// <summary>
/// The browser tests from design 11.2, run against a local challenge server with a real headless
/// Chrome: the actual challenge handling, the actual page lifecycle, the actual document read, the
/// actual resource blocking and the actual session recycling. None of it needs Meta.
/// </summary>
[Trait("Category", "Browser")]
[Collection("browser-host")]
public sealed class MetaBrowserHostTests
{
    [Fact]
    public async Task The_challenge_is_handled_once_per_session()
    {
        using var server = new ChallengeFixtureServer(MetaDocuments.Small(3));
        await using var pool = Pool(sessionMaxSearches: 20);

        var first = await FetchAsync(pool, server.LibraryUrl());
        var second = await FetchAsync(pool, server.LibraryUrl());

        // Measured behaviour: a second search in the same session skips the challenge entirely.
        Assert.True(first.ChallengeHandled);
        Assert.False(second.ChallengeHandled);
        Assert.Equal(1, server.ChallengeResponses);
        Assert.Equal(1, server.VerifyPosts);
        Assert.Equal(2, server.DocumentResponses);

        Assert.True(MetaRelayParser.TryParse(first.Html, out var firstPage));
        Assert.True(MetaRelayParser.TryParse(second.Html, out var secondPage));
        Assert.Equal(3, firstPage.Records.Count);
        Assert.Equal(3, secondPage.Records.Count);
    }

    [Fact]
    public async Task Blocking_images_and_fonts_keeps_every_record_and_keeps_them_off_the_wire()
    {
        using var server = new ChallengeFixtureServer(MetaDocuments.Small(4));
        await using var pool = Pool();

        var document = await FetchAsync(pool, server.LibraryUrl());

        Assert.True(document.RequestsAborted >= 1, $"aborted {document.RequestsAborted} of {document.RequestsIssued}");
        Assert.Equal(0, server.ImageRequests);
        Assert.Equal(0, server.FontRequests);

        Assert.True(MetaRelayParser.TryParse(document.Html, out var page));
        Assert.Equal(4, page.Records.Count);
    }

    [Fact]
    public async Task A_session_is_retired_at_its_search_budget_and_a_new_one_takes_over()
    {
        using var server = new ChallengeFixtureServer(MetaDocuments.Small(2));
        await using var pool = Pool(sessionMaxSearches: 3);

        var sessionIds = new List<string>();

        for (var search = 0; search < 7; search++)
        {
            await using var lease = await pool.AcquireAsync(TestContext.Current.CancellationToken);
            sessionIds.Add(lease.Session.SessionId);

            var document = await lease.Session.FetchAsync(Request(server), TestContext.Current.CancellationToken);
            Assert.True(MetaRelayParser.TryParse(document.Html, out var page));
            Assert.Equal(2, page.Records.Count);
        }

        // Seven searches at three per session: three sessions, two retirements, one process.
        Assert.Equal(3, sessionIds.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(2, pool.Snapshot().SessionsRetired);
        Assert.Equal(1, pool.Snapshot().ProcessGeneration);
        Assert.Equal(7, pool.Snapshot().SearchesServed);
    }

    [Fact]
    public async Task The_host_serves_a_document_over_its_endpoint_and_keeps_the_session_warm()
    {
        using var server = new ChallengeFixtureServer(MetaDocuments.Small(3));

        // One slot, so a second lease is guaranteed to come back to the same warm session.
        Environment.SetEnvironmentVariable("Browser__PoolSize", "1");

        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?>(StringComparer.Ordinal)
                {
                    ["Browser:PoolSize"] = "1",
                    ["Browser:SessionMaxSearches"] = "20",
                    ["Browser:NavigationTimeoutSeconds"] = "20",
                })));

        using var http = factory.CreateClient();
        using var host = new BrowserHostPool(http);

        var first = await FetchOverHostAsync(host, server.LibraryUrl());
        var second = await FetchOverHostAsync(host, server.LibraryUrl());

        Assert.True(first.ChallengeHandled);
        Assert.False(second.ChallengeHandled);
        Assert.Equal(1, server.ChallengeResponses);

        Assert.True(MetaRelayParser.TryParse(first.Html, out var page));
        Assert.Equal(3, page.Records.Count);
    }

    [Fact]
    public async Task The_host_answers_a_fetch_for_a_session_it_never_leased()
    {
        using var server = new ChallengeFixtureServer(MetaDocuments.Small(1));

        await using var factory = new WebApplicationFactory<Program>();
        using var http = factory.CreateClient();

        using var response = await http.PostAsJsonAsync(
            "sessions/not-a-session/fetch",
            new FetchRequestDto(server.LibraryUrl().AbsoluteUri, null, null),
            TestContext.Current.CancellationToken);

        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    private static BrowserPool Pool(int sessionMaxSearches = 20)
    {
        var options = new BrowserOptions
        {
            PoolSize = 1,
            SessionMaxSearches = sessionMaxSearches,
            ProcessMaxSearches = 100,
            ChallengeTimeoutSeconds = 8,
            NavigationTimeoutSeconds = 20,
        };

        return new BrowserPool(new PlaywrightBrowserProcessFactory(options), options, TimeProvider.System);
    }

    private static BrowserRequest Request(ChallengeFixtureServer server) =>
        new(server.LibraryUrl(), MetaEndpoints.RelaySearchKey);

    private static async Task<BrowserDocument> FetchAsync(BrowserPool pool, Uri url)
    {
        await using var lease = await pool.AcquireAsync(TestContext.Current.CancellationToken);

        return await lease.Session.FetchAsync(
            new BrowserRequest(url, MetaEndpoints.RelaySearchKey),
            TestContext.Current.CancellationToken);
    }

    private static async Task<BrowserDocument> FetchOverHostAsync(BrowserHostPool host, Uri url)
    {
        await using var lease = await host.AcquireAsync(TestContext.Current.CancellationToken);

        return await lease.Session.FetchAsync(
            new BrowserRequest(url, MetaEndpoints.RelaySearchKey),
            TestContext.Current.CancellationToken);
    }
}
