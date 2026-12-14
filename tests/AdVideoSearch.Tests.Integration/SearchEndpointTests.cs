using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdVideoSearch.Tests.Integration.Accounts;

namespace AdVideoSearch.Tests.Integration;

/// <summary>
/// The API end to end over the captured Google responses: one search returns real cards, and the
/// endpoint that a browser calls carries the per-source outcome and the download label the UI
/// renders from.
/// </summary>
public sealed class SearchEndpointTests : IClassFixture<AccountsApiFactory>
{
    private readonly AccountsApiFactory _factory;

    public SearchEndpointTests(AccountsApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_search_returns_the_cards_the_grid_needs()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var response = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        var cards = document.RootElement.GetProperty("cards");
        Assert.Equal(76, cards.GetArrayLength());

        var sources = document.RootElement.GetProperty("sources");
        Assert.Equal(1, sources.GetArrayLength());
        Assert.Equal("Google", sources[0].GetProperty("source").GetString());
        Assert.Equal("Ok", sources[0].GetProperty("state").GetString());
        Assert.Equal(76, sources[0].GetProperty("returned").GetInt32());

        foreach (var card in cards.EnumerateArray())
        {
            Assert.False(string.IsNullOrEmpty(card.GetProperty("internalKey").GetString()));
            Assert.StartsWith("https://adstransparency.google.com/advertiser/", card.GetProperty("sourceUrl").GetString(), StringComparison.Ordinal);
            Assert.False(card.GetProperty("downloadable").GetBoolean());
            Assert.Equal(
                "This ad plays in a preview only. There is no file to download.",
                card.GetProperty("downloadNote").GetString());
        }
    }

    [Fact]
    public async Task A_bad_keyword_is_a_400_that_names_the_field()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var response = await account.Http.PostAsJsonAsync(
            "/api/search",
            new { keyword = "n", country = "Egypt", sources = new[] { "Google" } },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("keyword", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_capabilities_endpoint_carries_the_preview_only_label()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var response = await account.Http.GetAsync("/api/sources", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"media\":\"PreviewOnly\"", body, StringComparison.Ordinal);
        Assert.Contains("\"supportsDateRangePush\":false", body, StringComparison.Ordinal);
        Assert.Contains("\"maxRecordsPerFetch\":40", body, StringComparison.Ordinal);
    }
}
