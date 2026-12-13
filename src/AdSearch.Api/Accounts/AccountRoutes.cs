using System.Globalization;
using AdSearch.Application.Accounts;
using Microsoft.AspNetCore.Authentication;

namespace AdSearch.Api.Accounts;

/// <summary>
/// Registration, sign-in, the session, the terms gate and the usage meter. These routes are the
/// commercial surface's front door (design 13, M6); the rules they call live in
/// <see cref="AccountService"/> so the tests exercise the same code the routes do.
/// </summary>
internal static class AccountRoutes
{
    internal static IEndpointRouteBuilder MapAccountRoutes(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        // Open routes: the two a visitor can reach without a session, and the confirmation link.
        app.MapPost("/api/accounts/register", RegisterAsync);
        app.MapPost("/api/accounts/sign-in", SignInAsync);
        app.MapGet("/api/accounts/confirm", ConfirmAsync);

        // The documents a visitor must read before registering. Open, because a sign-up screen has
        // to show the terms and their version before there is a session to read them with; it
        // returns the current documents only, never anyone's acceptances.
        app.MapGet("/api/accounts/terms/current", (AccountService accounts) =>
            Results.Ok(accounts.Terms.Documents
                .Select(document => new TermsDocumentDto(document.Name, document.Version, document.Url))
                .ToArray()));

        var account = app.MapGroup("/api/accounts").RequireAuthorization(AccountPolicies.Account);

        account.MapPost("/sign-out", (Delegate)SignOutAsync);
        account.MapGet("/me", MeAsync);
        account.MapGet("/usage", UsageAsync);
        account.MapGet("/terms", TermsAsync);
        account.MapPost("/terms", AcceptTermsAsync);

        return app;
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequestDto request,
        HttpContext http,
        AccountService accounts,
        IpHasher hasher,
        AccountOptions options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var signUp = await accounts
            .RegisterAsync(
                new SignUpRequest(
                    request.Email ?? string.Empty,
                    request.Password ?? string.Empty,
                    request.Country ?? string.Empty,
                    (request.Terms ?? []).Select(term => new TermsAcceptanceRequest(term.Document ?? string.Empty, term.Version ?? string.Empty)).ToArray()),
                hasher.Hash(http.Connection.RemoteIpAddress?.ToString()),
                ct)
            .ConfigureAwait(false);

        if (signUp.Account is { } created)
        {
            await SessionCookie
                .IssueAsync(http, created, persistent: false, TimeSpan.FromDays(options.CookieDays), ct)
                .ConfigureAwait(false);

            return Results.Created("/api/accounts/me", AccountDto.From(created));
        }

        return signUp.Outcome switch
        {
            SignUpOutcome.TermsNotAccepted => Results.Json(
                new
                {
                    message = signUp.Message,
                    documents = signUp.Unaccepted.Select(document => new TermsDocumentDto(document.Name, document.Version, document.Url)).ToArray(),
                },
                statusCode: StatusCodes.Status400BadRequest),
            SignUpOutcome.EmailTaken => Results.Json(
                new { message = signUp.Message },
                statusCode: StatusCodes.Status409Conflict),
            _ => Results.Json(new { message = signUp.Message }, statusCode: StatusCodes.Status400BadRequest),
        };
    }

    private static async Task<IResult> SignInAsync(
        SignInRequestDto request,
        HttpContext http,
        AccountService accounts,
        AccountOptions options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var check = await accounts.SignInAsync(request.Email ?? string.Empty, request.Password ?? string.Empty, ct).ConfigureAwait(false);

        switch (check.Outcome)
        {
            case SignInOutcome.Success when check.Account is { } account:
                await SessionCookie
                    .IssueAsync(http, account, request.RememberMe is true, TimeSpan.FromDays(options.CookieDays), ct)
                    .ConfigureAwait(false);

                return Results.Ok(AccountDto.From(account));

            case SignInOutcome.LockedOut:
                http.Response.Headers.RetryAfter = ((int)Math.Ceiling(check.RetryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

                return Results.Json(
                    new { message = "Too many failed attempts. This account is locked for a few minutes." },
                    statusCode: StatusCodes.Status423Locked);

            case SignInOutcome.EmailNotConfirmed:
                return Results.Json(
                    new { message = "Confirm your email address before signing in." },
                    statusCode: StatusCodes.Status403Forbidden);

            case SignInOutcome.Suspended:
                return Results.Json(
                    new { message = "This account is suspended." },
                    statusCode: StatusCodes.Status403Forbidden);

            default:
                // One sentence for an unknown address and for a wrong password: the difference is
                // an oracle that tells an attacker which addresses have accounts.
                return Results.Json(
                    new { message = "That email and password do not match an account." },
                    statusCode: StatusCodes.Status401Unauthorized);
        }
    }

    private static async Task<IResult> SignOutAsync(HttpContext http)
    {
        await http.SignOutAsync(SessionCookie.Scheme).ConfigureAwait(false);

        return Results.NoContent();
    }

    private static async Task<IResult> MeAsync(
        HttpContext http,
        CallerAccessor callers,
        AccountService accounts,
        QuotaService quotas,
        CancellationToken ct)
    {
        var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
        var usage = await quotas.UsageAsync(account, ct).ConfigureAwait(false);
        var terms = await accounts.TermsStatusAsync(account, ct).ConfigureAwait(false);

        return Results.Ok(new AccountSummaryDto(AccountDto.From(account), QuotaDto.From(usage), TermsStateDto.From(terms)));
    }

    private static async Task<IResult> UsageAsync(
        HttpContext http,
        CallerAccessor callers,
        QuotaService quotas,
        CancellationToken ct)
    {
        var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
        var usage = await quotas.UsageAsync(account, ct).ConfigureAwait(false);

        return Results.Ok(QuotaDto.From(usage));
    }

    private static async Task<IResult> TermsAsync(
        HttpContext http,
        CallerAccessor callers,
        AccountService accounts,
        CancellationToken ct)
    {
        var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
        var terms = await accounts.TermsStatusAsync(account, ct).ConfigureAwait(false);

        return Results.Ok(TermsStateDto.From(terms));
    }

    private static async Task<IResult> AcceptTermsAsync(
        AcceptTermsRequestDto request,
        HttpContext http,
        CallerAccessor callers,
        AccountService accounts,
        IpHasher hasher,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);

        var outcome = await accounts
            .AcceptTermsAsync(
                account,
                request.Document ?? string.Empty,
                request.Version ?? string.Empty,
                hasher.Hash(http.Connection.RemoteIpAddress?.ToString()),
                ct)
            .ConfigureAwait(false);

        return outcome switch
        {
            TermsAcceptanceOutcome.Accepted => Results.NoContent(),
            TermsAcceptanceOutcome.UnknownDocument => Results.Json(
                new { message = "There is no current document with that name." },
                statusCode: StatusCodes.Status404NotFound),
            _ => Results.Json(
                new
                {
                    message = "That is not the current version of the document. Read the current one and accept that.",
                    current = accounts.Terms.Current(request.Document ?? string.Empty) is { } document
                        ? new TermsDocumentDto(document.Name, document.Version, document.Url)
                        : null,
                },
                statusCode: StatusCodes.Status409Conflict),
        };
    }

    private static async Task<IResult> ConfirmAsync(
        Guid account,
        string? token,
        AccountService accounts,
        CancellationToken ct)
    {
        var confirmed = await accounts.ConfirmEmailAsync(account, token ?? string.Empty, ct).ConfigureAwait(false);

        return confirmed
            ? Results.Ok(new { message = "Your email address is confirmed." })
            : Results.Json(
                new { message = "That confirmation link is not valid. Request a new one and try again." },
                statusCode: StatusCodes.Status400BadRequest);
    }
}
