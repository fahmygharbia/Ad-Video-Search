using System.Security.Claims;
using AdVideoSearch.Application.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace AdVideoSearch.Api.Accounts;

/// <summary>What a browser posts to register.</summary>
public sealed record RegisterRequestDto(
    string? Email,
    string? Password,
    string? Country,
    IReadOnlyList<TermsRequestDto>? Terms);

/// <summary>One document the browser says the user read, at the version it was shown.</summary>
public sealed record TermsRequestDto(string? Document, string? Version);

/// <summary>What a browser posts to sign in.</summary>
public sealed record SignInRequestDto(string? Email, string? Password, bool? RememberMe);

/// <summary>What a browser posts to accept one document later, when a new version is published.</summary>
public sealed record AcceptTermsRequestDto(string? Document, string? Version);

/// <summary>An account as its owner sees it. The password hash is not here, and no route returns one.</summary>
public sealed record AccountDto(
    Guid Id,
    string Email,
    string Role,
    string Status,
    string DefaultCountry,
    DateTimeOffset CreatedAt,
    bool EmailVerified)
{
    public static AccountDto From(AccountContext account)
    {
        ArgumentNullException.ThrowIfNull(account);

        return new AccountDto(
            account.Id,
            account.Email,
            account.Role.ToString(),
            account.Status.ToString(),
            account.DefaultCountry,
            account.CreatedAt,
            account.EmailVerified);
    }

    public static AccountDto From(AccountRecord account)
    {
        ArgumentNullException.ThrowIfNull(account);

        return new AccountDto(
            account.Id,
            account.Email,
            account.Role.ToString(),
            account.Status.ToString(),
            account.DefaultCountry,
            account.CreatedAt,
            account.EmailVerifiedAt is not null);
    }
}

/// <summary>
/// The usage meter: what was used against the limit in force now, when each window renews, and which
/// plan those limits came from. The plan's code travels with the numbers so a screen can say what
/// the account is on as well as what it has left.
/// </summary>
public sealed record QuotaDto(
    int SearchesThisHour,
    int SearchesPerHour,
    int SearchesToday,
    int SearchesPerDay,
    int DownloadsToday,
    int DownloadsPerDay,
    int ConcurrentSearches,
    int ConcurrentDownloads,
    DateTimeOffset HourRenewsAt,
    DateTimeOffset DayRenewsAt,
    string PlanCode,
    bool Ramped)
{
    public static QuotaDto From(UsageReport report)
    {
        ArgumentNullException.ThrowIfNull(report);

        return new QuotaDto(
            report.Usage.SearchesThisHour,
            report.Limits.SearchesPerHour,
            report.Usage.SearchesToday,
            report.Limits.SearchesPerDay,
            report.Usage.DownloadsToday,
            report.Limits.DownloadsPerDay,
            report.Limits.ConcurrentSearches,
            report.Limits.ConcurrentDownloads,
            report.HourRenewsAt,
            report.DayRenewsAt,
            report.Limits.PlanCode,
            report.Limits.Ramped);
    }
}

/// <summary>One current document, the version the product enforces, and where to read it.</summary>
public sealed record TermsDocumentDto(string Document, string Version, string Url);

/// <summary>One recorded acceptance, which is what proves consent after the fact.</summary>
public sealed record TermsAcceptanceDto(string Document, string Version, DateTimeOffset AcceptedAt);

/// <summary>What this account has agreed to and what it still owes.</summary>
public sealed record TermsStateDto(
    IReadOnlyList<TermsDocumentDto> Current,
    IReadOnlyList<TermsAcceptanceDto> Accepted,
    IReadOnlyList<TermsDocumentDto> Unaccepted)
{
    public static TermsStateDto From(TermsStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);

        return new TermsStateDto(
            status.Current.Select(ToDto).ToArray(),
            status.Accepted.Select(acceptance => new TermsAcceptanceDto(acceptance.Document, acceptance.Version, acceptance.AcceptedAt)).ToArray(),
            status.Unaccepted.Select(ToDto).ToArray());
    }

    private static TermsDocumentDto ToDto(TermsDocument document) => new(document.Name, document.Version, document.Url);
}

/// <summary>The whole account page in one answer: the account, what it used, what it agreed to and the plan it is on.</summary>
public sealed record AccountSummaryDto(AccountDto Account, QuotaDto Usage, TermsStateDto Terms, AccountSubscriptionDto Subscription);

/// <summary>
/// Issues the session cookie. One place builds the claims, so a session cannot be minted with a
/// different set of them.
/// </summary>
public static class SessionCookie
{
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;

    /// <summary>The cookie's name. One constant, so the tests and the browser agree with the server.</summary>
    public const string Name = "advideosearch.session";

    public static async Task IssueAsync(HttpContext http, AccountRecord account, bool persistent, TimeSpan lifetime, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(account);

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, account.Id.ToString("D")),
                new Claim(ClaimTypes.Email, account.Email),
                new Claim(ClaimTypes.Role, AdVideoSearch.Infrastructure.Accounts.AccountRoles.Name(account.Role)),
            ],
            Scheme);

        await http.SignInAsync(
            Scheme,
            new ClaimsPrincipal(identity),
            new AuthenticationProperties
            {
                IsPersistent = persistent,
                IssuedUtc = DateTimeOffset.UtcNow,
                ExpiresUtc = DateTimeOffset.UtcNow + lifetime,
            })
            .ConfigureAwait(false);
    }
}
