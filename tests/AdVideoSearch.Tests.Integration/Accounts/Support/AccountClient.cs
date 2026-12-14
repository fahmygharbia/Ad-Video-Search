using System.Net.Http.Json;
using AdVideoSearch.Api.Accounts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// A browser's view of one account: a cookie-carrying client, the account it belongs to, and the
/// calls the tests make on it. Registration goes through the real route, so the account is created
/// the way a user's is.
/// </summary>
public sealed class AccountClient
{
    /// <summary>Twelve characters with upper, lower and a digit, which is the policy the API enforces.</summary>
    public const string DefaultPassword = "Buyer-Passw0rd";

    private AccountClient(HttpClient http, AccountDto account, string password)
    {
        Http = http;
        Account = account;
        Password = password;
    }

    public HttpClient Http { get; }

    public AccountDto Account { get; }

    public string Password { get; }

    public Guid Id => Account.Id;

    /// <summary>The terms in force, read from the running API rather than restated here.</summary>
    public static IReadOnlyList<object> TermsInForce(WebApplicationFactory<Program> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        var options = factory.Services.GetRequiredService<AccountOptions>();

        return options.Terms
            .Select(term => (object)new { document = term.Name, version = term.Version })
            .ToArray();
    }

    public static string NewEmail() => $"buyer-{Guid.NewGuid():N}@advideosearch.test";

    /// <summary>Registers a new account and keeps the session cookie it is given.</summary>
    public static async Task<AccountClient> RegisterAsync(
        WebApplicationFactory<Program> factory,
        string? email = null,
        string? password = null,
        IReadOnlyList<object>? terms = null)
    {
        ArgumentNullException.ThrowIfNull(factory);

        var http = factory.CreateClient();
        var secret = password ?? DefaultPassword;

        using var response = await http.PostAsJsonAsync(
            "/api/accounts/register",
            new { email = email ?? NewEmail(), password = secret, country = "Egypt", terms = terms ?? TermsInForce(factory) },
            TestContext.Current.CancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Registration failed with {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)}");
        }

        var account = await response.Content.ReadFromJsonAsync<AccountDto>(TestContext.Current.CancellationToken)
            ?? throw new InvalidOperationException("Registration returned no account.");

        return new AccountClient(http, account, secret);
    }

    /// <summary>A client with no session at all, which is what a stranger has.</summary>
    public static HttpClient Anonymous(WebApplicationFactory<Program> factory) => factory.CreateClient();

    /// <summary>Searches, and returns the response so the test can assert on the status and the sentence.</summary>
    public Task<HttpResponseMessage> SearchAsync(string keyword = "nike") =>
        Http.PostAsJsonAsync(
            "/api/search",
            new
            {
                keyword,
                country = "Egypt",
                from = "2020-01-01",
                to = "2026-12-13",
                videoOnly = false,
                resultsPerSource = 150,
                sources = new[] { "Google" },
            },
            TestContext.Current.CancellationToken);

    public Task<HttpResponseMessage> DownloadAsync(string internalKey = "google:CR1") =>
        Http.PostAsJsonAsync(
            "/api/downloads",
            new { source = "Google", internalKey },
            TestContext.Current.CancellationToken);

    public Task<HttpResponseMessage> CreateBatchAsync(int count) =>
        Http.PostAsJsonAsync(
            "/api/batches",
            new
            {
                name = "test-batch",
                items = Enumerable.Range(1, count).Select(index => new
                {
                    source = "Google",
                    surface = "TransparencyCenter",
                    internalKey = $"google:CR{index}",
                    label = $"Advertiser {index}",
                    adId = $"CR{index}",
                    advertiser = $"Advertiser {index}",
                    firstShown = "2026-11-01",
                }).ToArray(),
            },
            TestContext.Current.CancellationToken);

    public async Task<AccountSummaryDto> MeAsync()
    {
        using var response = await Http.GetAsync("/api/accounts/me", TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<AccountSummaryDto>(TestContext.Current.CancellationToken)
            ?? throw new InvalidOperationException("/api/accounts/me returned nothing.");
    }
}
