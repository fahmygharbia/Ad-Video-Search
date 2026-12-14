using AdVideoSearch.Application.Common;
using System.Globalization;
using AdVideoSearch.Application;
using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Application.Billing;
using Microsoft.AspNetCore.Authentication;

namespace AdVideoSearch.Api.Accounts;

/// <summary>
/// Registration, sign-in, the session, the terms gate, the usage meter and the account's plan. These
/// routes are the commercial surface's front door (design 13); the rules they call live in
/// <see cref="AccountService"/> and <see cref="PlanService"/> so the tests exercise the same code the
/// routes do.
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
        account.MapGet("/subscription", SubscriptionAsync);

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
            SignUpOutcome.TermsNotAccepted => Problems.Of(
                http,
                StatusCodes.Status400BadRequest,
                ErrorCodes.TermsNotAccepted,
                signUp.Message,
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["documents"] = signUp.Unaccepted.Select(Document).ToArray(),
                }),
            SignUpOutcome.EmailTaken => Problems.Of(http, StatusCodes.Status409Conflict, ErrorCodes.EmailTaken, signUp.Message),
            SignUpOutcome.InvalidEmail => Problems.Of(http, StatusCodes.Status400BadRequest, ErrorCodes.InvalidEmail, signUp.Message),
            SignUpOutcome.WeakPassword => Problems.Of(
                http,
                StatusCodes.Status400BadRequest,
                ErrorCodes.WeakPassword,
                signUp.Message,
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["minimumLength"] = 12 }),
            _ => Problems.Of(http, StatusCodes.Status400BadRequest, ErrorCodes.WeakPassword, signUp.Message),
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
                return Problems.Of(
                    http,
                    StatusCodes.Status423Locked,
                    ErrorCodes.AccountLockedOut,
                    "Too many failed attempts. This account is locked for a few minutes.",
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["retryAfterSeconds"] = (int)Math.Ceiling(check.RetryAfter.TotalSeconds),
                    },
                    check.RetryAfter);

            case SignInOutcome.EmailNotConfirmed:
                return Problems.Of(http, StatusCodes.Status403Forbidden, ErrorCodes.EmailNotConfirmed, "Confirm your email address before signing in.");

            case SignInOutcome.Suspended:
                return Problems.Of(http, StatusCodes.Status403Forbidden, ErrorCodes.AccountSuspended, "This account is suspended.");

            default:
                // One answer for an unknown address and for a wrong password: the difference is an
                // oracle that tells an attacker which addresses have accounts.
                return Problems.Of(http, StatusCodes.Status401Unauthorized, ErrorCodes.CredentialsInvalid, "That email and password do not match an account.");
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
        PlanService plans,
        PlanCatalogSettings settings,
        QuotaService quotas,
        CancellationToken ct)
    {
        var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
        var usage = await quotas.UsageAsync(account, ct).ConfigureAwait(false);
        var terms = await accounts.TermsStatusAsync(account, ct).ConfigureAwait(false);
        var subscription = await SubscriptionDtoAsync(http, plans, settings, account.Id, usage, ct).ConfigureAwait(false);

        return Results.Ok(new AccountSummaryDto(AccountDto.From(account), QuotaDto.From(usage), TermsStateDto.From(terms), subscription));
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

    /// <summary>
    /// The account's plan, in the language the request asks for: the plan's own name and description
    /// come from the catalogue, never from a sentence this API wrote.
    /// </summary>
    private static async Task<IResult> SubscriptionAsync(
        HttpContext http,
        CallerAccessor callers,
        PlanService plans,
        PlanCatalogSettings settings,
        QuotaService quotas,
        CancellationToken ct)
    {
        var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
        var usage = await quotas.UsageAsync(account, ct).ConfigureAwait(false);
        var subscription = await SubscriptionDtoAsync(http, plans, settings, account.Id, usage, ct).ConfigureAwait(false);

        return Results.Ok(subscription);
    }

    private static async Task<AccountSubscriptionDto> SubscriptionDtoAsync(
        HttpContext http,
        PlanService plans,
        PlanCatalogSettings settings,
        Guid accountId,
        UsageReport usage,
        CancellationToken ct)
    {
        var language = Languages.Resolve(http, settings);
        var view = await plans.SubscriptionForAsync(accountId, ct).ConfigureAwait(false);

        return new AccountSubscriptionDto(
            PlanDto.From(view.Plan, language, settings),
            SubscriptionDto.From(view),
            QuotaDto.From(usage));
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
            TermsAcceptanceOutcome.UnknownDocument => Problems.Of(
                http,
                StatusCodes.Status404NotFound,
                ErrorCodes.TermsUnknownDocument,
                "There is no current document with that name.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["document"] = request.Document }),
            _ => Problems.Of(
                http,
                StatusCodes.Status409Conflict,
                ErrorCodes.TermsStaleVersion,
                "That is not the current version of the document. Read the current one and accept that.",
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["document"] = request.Document,
                    ["version"] = request.Version,
                    ["current"] = accounts.Terms.Current(request.Document ?? string.Empty) is { } document
                        ? Document(document)
                        : null,
                }),
        };
    }

    private static async Task<IResult> ConfirmAsync(
        Guid account,
        string? token,
        HttpContext http,
        AccountService accounts,
        CancellationToken ct)
    {
        var confirmed = await accounts.ConfirmEmailAsync(account, token ?? string.Empty, ct).ConfigureAwait(false);

        return confirmed
            ? Results.Ok(new { confirmed = true })
            : Problems.Of(http, StatusCodes.Status400BadRequest, ErrorCodes.ConfirmationInvalid, "That confirmation link is not valid. Request a new one and try again.");
    }

    /// <summary>A document as a value a client can render, which is the name, the version and the link.</summary>
    private static object Document(TermsDocument document) =>
        new { document = document.Name, version = document.Version, url = document.Url };
}
