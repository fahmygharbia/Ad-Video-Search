using System.Net;
using System.Net.Http.Json;
using AdVideoSearch.Api.Accounts;
using AdVideoSearch.Infrastructure.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// The terms gate: what is recorded, when it closes, and what the user is told when it does. The
/// record is a document and a version with a time, so "what did this user agree to" survives the
/// document changing.
/// </summary>
public sealed class TermsTests : IClassFixture<AccountsApiFactory>
{
    private readonly AccountsApiFactory _factory;

    public TermsTests(AccountsApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Registering_accepts_the_current_terms_and_the_member_can_search()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var search = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
    }

    [Fact]
    public async Task The_acceptance_records_the_version_the_time_and_a_hashed_address()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();

        var rows = await db.TermsAcceptances
            .AsNoTracking()
            .Where(row => row.UserId == account.Id)
            .ToListAsync(TestContext.Current.CancellationToken);

        var expectedHash = new IpHasher(new AccountOptions { IpHashPepper = AccountsApiFactory.TestPepper }).Hash("127.0.0.1");

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.Equal("1.0", row.Version);
            Assert.Equal(_factory.Clock.GetUtcNow(), row.AcceptedAt);
            Assert.Equal(expectedHash, row.IpHash);
            Assert.Equal(64, row.IpHash!.Length);
            Assert.NotEqual("127.0.0.1", row.IpHash);
        });

        Assert.Contains(rows, row => row.Document == "terms-of-service");
        Assert.Contains(rows, row => row.Document == "privacy-policy");
    }

    [Fact]
    public async Task A_document_that_moved_on_closes_the_gate_and_names_itself()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        await MakeStaleAsync(account.Id, "terms-of-service");

        using var search = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.Forbidden, search.StatusCode);

        var body = await search.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("Accept the current terms", body, StringComparison.Ordinal);
        Assert.Contains("terms-of-service", body, StringComparison.Ordinal);
        Assert.DoesNotContain("privacy-policy", body, StringComparison.Ordinal);

        var terms = await account.Http.GetFromJsonAsync<TermsStateDto>("/api/accounts/terms", TestContext.Current.CancellationToken);

        Assert.NotNull(terms);
        Assert.Single(terms.Unaccepted);
        Assert.Equal("terms-of-service", terms.Unaccepted[0].Document);
    }

    [Fact]
    public async Task Accepting_the_current_version_opens_the_gate_again()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        await MakeStaleAsync(account.Id, "terms-of-service");

        using var refused = await account.SearchAsync();
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);

        using var accepted = await account.Http.PostAsJsonAsync(
            "/api/accounts/terms",
            new { document = "terms-of-service", version = "1.0" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);

        using var search = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
    }

    [Fact]
    public async Task Accepting_an_old_version_is_refused_and_the_current_one_is_named()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var response = await account.Http.PostAsJsonAsync(
            "/api/accounts/terms",
            new { document = "terms-of-service", version = "0.9" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("not the current version", body, StringComparison.Ordinal);
        Assert.Contains("\"version\":\"1.0\"", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_document_we_do_not_publish_is_a_404()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var response = await account.Http.PostAsJsonAsync(
            "/api/accounts/terms",
            new { document = "marketing-consent", version = "1.0" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// Stands in for publishing a new version of a document: the stored acceptance is moved back a
    /// version, which is exactly the state a user is in the moment the current version changes.
    /// </summary>
    private async Task MakeStaleAsync(Guid userId, string document)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();

        var rows = await db.TermsAcceptances
            .Where(row => row.UserId == userId && row.Document == document)
            .ToListAsync(TestContext.Current.CancellationToken);

        Assert.NotEmpty(rows);

        foreach (var row in rows)
        {
            row.Version = "0.9";
        }

        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
