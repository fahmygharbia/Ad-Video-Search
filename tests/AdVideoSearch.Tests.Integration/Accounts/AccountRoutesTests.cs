using System.Text.Json;
using System.Net;
using System.Net.Http.Json;
using AdVideoSearch.Api.Accounts;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// The account routes as a browser meets them: registration, the session, sign-in, the lockout and
/// the sentence every refusal carries.
/// </summary>
public sealed class AccountRoutesTests : IClassFixture<AccountsApiFactory>
{
    private readonly AccountsApiFactory _factory;

    public AccountRoutesTests(AccountsApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Registration_creates_an_account_and_signs_it_in()
    {
        var email = AccountClient.NewEmail();

        using var response = await AccountClient.Anonymous(_factory).PostAsJsonAsync(
            "/api/accounts/register",
            new { email, password = AccountClient.DefaultPassword, country = "Egypt", terms = AccountClient.TermsInForce(_factory) },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var account = await response.Content.ReadFromJsonAsync<AccountDto>(TestContext.Current.CancellationToken);

        Assert.NotNull(account);
        Assert.Equal(email, account.Email);
        Assert.Equal("User", account.Role);
        Assert.Equal("Active", account.Status);
        Assert.Equal("Egypt", account.DefaultCountry);
        Assert.False(account.EmailVerified);
        Assert.Contains(
            response.Headers.GetValues("Set-Cookie"),
            cookie => cookie.Contains(SessionCookie.Name, StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_session_cookie_is_http_only_and_strict()
    {
        using var response = await AccountClient.Anonymous(_factory).PostAsJsonAsync(
            "/api/accounts/register",
            new { email = AccountClient.NewEmail(), password = AccountClient.DefaultPassword, country = "Egypt", terms = AccountClient.TermsInForce(_factory) },
            TestContext.Current.CancellationToken);

        var cookie = response.Headers.GetValues("Set-Cookie").Single(value => value.StartsWith(SessionCookie.Name, StringComparison.Ordinal));

        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(AccountClient.DefaultPassword, cookie, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_email_can_only_belong_to_one_account()
    {
        var first = await AccountClient.RegisterAsync(_factory);

        using var second = await AccountClient.Anonymous(_factory).PostAsJsonAsync(
            "/api/accounts/register",
            new { email = first.Account.Email, password = AccountClient.DefaultPassword, country = "Egypt", terms = AccountClient.TermsInForce(_factory) },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Contains("already uses this email", await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_weak_password_is_refused_with_the_reason()
    {
        using var response = await AccountClient.Anonymous(_factory).PostAsJsonAsync(
            "/api/accounts/register",
            new { email = AccountClient.NewEmail(), password = "short", country = "Egypt", terms = AccountClient.TermsInForce(_factory) },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("password", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("12", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Registration_without_the_current_terms_is_refused_and_names_them()
    {
        using var response = await AccountClient.Anonymous(_factory).PostAsJsonAsync(
            "/api/accounts/register",
            new { email = AccountClient.NewEmail(), password = AccountClient.DefaultPassword, country = "Egypt", terms = Array.Empty<object>() },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("terms-of-service", body, StringComparison.Ordinal);
        Assert.Contains("privacy-policy", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_old_version_of_a_document_is_not_an_acceptance()
    {
        using var response = await AccountClient.Anonymous(_factory).PostAsJsonAsync(
            "/api/accounts/register",
            new
            {
                email = AccountClient.NewEmail(),
                password = AccountClient.DefaultPassword,
                country = "Egypt",
                terms = new[] { new { document = "terms-of-service", version = "0.1" }, new { document = "privacy-policy", version = "0.1" } },
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("terms-of-service 1.0", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Signing_in_with_the_right_password_returns_the_account()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var client = AccountClient.Anonymous(_factory);

        using var response = await client.PostAsJsonAsync(
            "/api/accounts/sign-in",
            new { email = account.Account.Email, password = account.Password },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var signedIn = await response.Content.ReadFromJsonAsync<AccountDto>(TestContext.Current.CancellationToken);

        Assert.NotNull(signedIn);
        Assert.Equal(account.Id, signedIn.Id);
    }

    [Fact]
    public async Task A_wrong_password_and_an_unknown_email_read_the_same()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var client = AccountClient.Anonymous(_factory);

        using var wrongPassword = await client.PostAsJsonAsync(
            "/api/accounts/sign-in",
            new { email = account.Account.Email, password = "Wrong-Passw0rd" },
            TestContext.Current.CancellationToken);

        using var unknownEmail = await client.PostAsJsonAsync(
            "/api/accounts/sign-in",
            new { email = AccountClient.NewEmail(), password = AccountClient.DefaultPassword },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);

        // The two answers are the same document, down to the code the client translates. The only
        // thing that differs is the trace id, which belongs to the request rather than to the
        // account and so tells an attacker nothing.
        using var wrong = JsonDocument.Parse(await wrongPassword.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using var unknown = JsonDocument.Parse(await unknownEmail.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));

        Assert.Equal("account.credentials_invalid", wrong.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            WithoutTrace(wrong.RootElement),
            WithoutTrace(unknown.RootElement));
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_and_the_answer_says_how_long()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var client = AccountClient.Anonymous(_factory);

        for (var attempt = 1; attempt <= 4; attempt++)
        {
            using var refused = await client.PostAsJsonAsync(
                "/api/accounts/sign-in",
                new { email = account.Account.Email, password = "Wrong-Passw0rd" },
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        using var locked = await client.PostAsJsonAsync(
            "/api/accounts/sign-in",
            new { email = account.Account.Email, password = "Wrong-Passw0rd" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Locked, locked.StatusCode);
        Assert.True(locked.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Contains("locked", await locked.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        // The right password does not open a locked account.
        using var stillLocked = await client.PostAsJsonAsync(
            "/api/accounts/sign-in",
            new { email = account.Account.Email, password = account.Password },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Locked, stillLocked.StatusCode);
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using (var signedIn = await account.Http.GetAsync("/api/accounts/me", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, signedIn.StatusCode);
        }

        using (var signOut = await account.Http.PostAsync("/api/accounts/sign-out", content: null, TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, signOut.StatusCode);
        }

        using var after = await account.Http.GetAsync("/api/accounts/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
    }

    [Fact]
    public async Task A_stranger_is_told_to_sign_in()
    {
        using var client = AccountClient.Anonymous(_factory);

        using var response = await client.GetAsync("/api/accounts/me", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Sign in", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Me_reports_the_account_the_usage_and_the_terms_it_agreed_to()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        var summary = await account.MeAsync();

        Assert.Equal(account.Id, summary.Account.Id);
        Assert.Equal(20, summary.Usage.SearchesPerHour);
        Assert.Equal(40, summary.Usage.SearchesPerDay);
        Assert.Equal(30, summary.Usage.DownloadsPerDay);
        Assert.Equal(1, summary.Usage.ConcurrentSearches);
        Assert.Equal(2, summary.Usage.ConcurrentDownloads);
        Assert.Empty(summary.Terms.Unaccepted);
        Assert.Equal(2, summary.Terms.Accepted.Count);
        Assert.All(summary.Terms.Accepted, acceptance => Assert.Equal("1.0", acceptance.Version));
    }

    [Fact]
    public async Task The_shipped_limits_are_the_design_values()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var response = await account.Http.GetAsync("/api/accounts/usage", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var usage = await response.Content.ReadFromJsonAsync<QuotaDto>(TestContext.Current.CancellationToken);

        Assert.NotNull(usage);
        Assert.Equal(20, usage.SearchesPerHour);
        Assert.Equal(40, usage.SearchesPerDay);
        Assert.Equal(30, usage.DownloadsPerDay);
        Assert.Equal(1, usage.ConcurrentSearches);
        Assert.Equal(2, usage.ConcurrentDownloads);
        Assert.Equal(0, usage.SearchesThisHour);
        Assert.Equal(0, usage.DownloadsToday);
    }

    /// <summary>The problem document with the one per-request member removed.</summary>
    private static string WithoutTrace(JsonElement problem)
    {
        var members = problem
            .EnumerateObject()
            .Where(member => !string.Equals(member.Name, "traceId", StringComparison.Ordinal))
            .OrderBy(member => member.Name, StringComparer.Ordinal)
            .Select(member => $"{member.Name}={member.Value.GetRawText()}");

        return string.Join('&', members);
    }
}
