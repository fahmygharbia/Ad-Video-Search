using AdSearch.Application.Accounts;
using AdSearch.Domain;

namespace AdSearch.Api.Accounts;

/// <summary>
/// The administrator surface (design 13, M6 "admin suspend"). It is deliberately small: list the
/// accounts and stop one, which is the abuse control that has to exist before a paying user does.
/// </summary>
internal static class AdminRoutes
{
    internal static IEndpointRouteBuilder MapAdminRoutes(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var admin = app.MapGroup("/api/admin").RequireAuthorization(AccountPolicies.Administrator);

        admin.MapGet("/accounts", ListAsync);
        admin.MapPost("/accounts/{accountId:guid}/suspend", (Guid accountId, HttpContext http, CallerAccessor callers, AccountService accounts, CancellationToken ct) =>
            ChangeAsync(http, callers, accounts, accountId, AccountStatus.Suspended, ct));
        admin.MapPost("/accounts/{accountId:guid}/activate", (Guid accountId, HttpContext http, CallerAccessor callers, AccountService accounts, CancellationToken ct) =>
            ChangeAsync(http, callers, accounts, accountId, AccountStatus.Active, ct));

        return app;
    }

    private static async Task<IResult> ListAsync(AccountService accounts, CancellationToken ct)
    {
        var listed = await accounts.ListAsync(200, ct).ConfigureAwait(false);

        return Results.Ok(listed.Select(AccountDto.From).ToArray());
    }

    private static async Task<IResult> ChangeAsync(
        HttpContext http,
        CallerAccessor callers,
        AccountService accounts,
        Guid accountId,
        AccountStatus status,
        CancellationToken ct)
    {
        var caller = await callers.RequireAsync(http, ct).ConfigureAwait(false);
        var change = await accounts.SetStatusAsync(caller, accountId, status, ct).ConfigureAwait(false);

        return change.Outcome switch
        {
            StatusChangeOutcome.Done => Results.NoContent(),
            StatusChangeOutcome.NotFound => Results.Json(
                new { message = change.Message },
                statusCode: StatusCodes.Status404NotFound),
            _ => Results.Json(new { message = change.Message }, statusCode: StatusCodes.Status403Forbidden),
        };
    }
}
