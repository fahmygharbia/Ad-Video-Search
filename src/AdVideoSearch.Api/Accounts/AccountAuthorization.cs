using AdVideoSearch.Application.Common;
using AdVideoSearch.Application;
using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace AdVideoSearch.Api.Accounts;

/// <summary>The policies every route group is named by, so a route never spells a rule out inline.</summary>
internal static class AccountPolicies
{
    /// <summary>Signed in, and the account is not suspended.</summary>
    public const string Account = "account";

    /// <summary>Signed in, not suspended, and the current terms are accepted.</summary>
    public const string Member = "member";

    /// <summary>An administrator.</summary>
    public const string Administrator = "administrator";
}

/// <summary>The account must exist and be active.</summary>
internal sealed class ActiveAccountRequirement : IAuthorizationRequirement;

/// <summary>The account must have accepted every current terms document at its current version.</summary>
internal sealed class TermsAcceptedRequirement : IAuthorizationRequirement;

internal sealed class ActiveAccountHandler : AuthorizationHandler<ActiveAccountRequirement>
{
    private readonly CallerAccessor _callers;

    public ActiveAccountHandler(CallerAccessor callers) =>
        _callers = callers ?? throw new ArgumentNullException(nameof(callers));

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ActiveAccountRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true || context.Resource is not HttpContext http)
        {
            return;
        }

        var account = await _callers.ResolveAsync(http, http.RequestAborted).ConfigureAwait(false);

        if (account is { Status: AccountStatus.Active })
        {
            context.Succeed(requirement);
        }
    }
}

internal sealed class TermsAcceptedHandler : AuthorizationHandler<TermsAcceptedRequirement>
{
    private readonly CallerAccessor _callers;
    private readonly ITermsRegister _terms;
    private readonly TermsPolicy _policy;

    public TermsAcceptedHandler(CallerAccessor callers, ITermsRegister terms, TermsPolicy policy)
    {
        _callers = callers ?? throw new ArgumentNullException(nameof(callers));
        _terms = terms ?? throw new ArgumentNullException(nameof(terms));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, TermsAcceptedRequirement requirement)
    {
        if (context.User.Identity?.IsAuthenticated != true || context.Resource is not HttpContext http)
        {
            return;
        }

        var account = await _callers.ResolveAsync(http, http.RequestAborted).ConfigureAwait(false);

        if (account is not { Status: AccountStatus.Active })
        {
            return;
        }

        var accepted = await _terms.AcceptedAsync(account.Id, http.RequestAborted).ConfigureAwait(false);

        if (_policy.Unaccepted(accepted).Count == 0)
        {
            context.Succeed(requirement);
        }
    }
}

/// <summary>
/// The refusal that goes with a failed policy, as the same problem document every other refusal in
/// this API uses: a stable code, the values a message needs, and an English detail for developers.
/// A 401 with an empty body tells a user nothing; a 401 with a code tells the screen what to say in
/// the reader's own language.
/// </summary>
internal sealed class AccountAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    public async Task HandleAsync(RequestDelegate next, HttpContext http, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(authorizeResult);

        if (authorizeResult.Succeeded)
        {
            await next(http).ConfigureAwait(false);

            return;
        }

        if (http.User.Identity?.IsAuthenticated != true)
        {
            await Problems
                .Of(http, StatusCodes.Status401Unauthorized, ErrorCodes.NotSignedIn, "Sign in to continue.")
                .ExecuteAsync(http)
                .ConfigureAwait(false);

            return;
        }

        var failed = authorizeResult.AuthorizationFailure?.FailedRequirements ?? [];

        if (failed.OfType<TermsAcceptedRequirement>().Any())
        {
            var owed = await UnacceptedAsync(http).ConfigureAwait(false);

            await Problems
                .Of(
                    http,
                    StatusCodes.Status403Forbidden,
                    ErrorCodes.TermsAcceptanceRequired,
                    "Accept the current terms to continue.",
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["documents"] = owed
                            .Select(document => new { document = document.Name, version = document.Version, url = document.Url })
                            .ToArray(),
                    })
                .ExecuteAsync(http)
                .ConfigureAwait(false);

            return;
        }

        if (failed.OfType<ActiveAccountRequirement>().Any())
        {
            await Problems
                .Of(
                    http,
                    StatusCodes.Status403Forbidden,
                    ErrorCodes.AccountSuspended,
                    "This account is suspended. Contact the address on the terms page if you think that is a mistake.")
                .ExecuteAsync(http)
                .ConfigureAwait(false);

            return;
        }

        await Problems
            .Of(http, StatusCodes.Status403Forbidden, ErrorCodes.AccountForbidden, "You do not have access to this.")
            .ExecuteAsync(http)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Only the documents this caller still owes, because a refusal that lists a document the user
    /// already accepted sends them looking for a problem that is not there.
    /// </summary>
    private static async Task<IReadOnlyList<TermsDocument>> UnacceptedAsync(HttpContext http)
    {
        var terms = http.RequestServices.GetRequiredService<TermsPolicy>();
        var callers = http.RequestServices.GetRequiredService<CallerAccessor>();
        var register = http.RequestServices.GetRequiredService<ITermsRegister>();

        var account = await callers.ResolveAsync(http, http.RequestAborted).ConfigureAwait(false);

        if (account is null)
        {
            return terms.Documents;
        }

        var accepted = await register.AcceptedAsync(account.Id, http.RequestAborted).ConfigureAwait(false);

        return terms.Unaccepted(accepted);
    }
}
