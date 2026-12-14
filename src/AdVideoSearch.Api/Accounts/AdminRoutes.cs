using AdVideoSearch.Application.Common;
using AdVideoSearch.Application;
using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Application.Billing;
using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Api.Accounts;

/// <summary>
/// The administrator surface (design 13): the accounts and their plans, the plan catalogue itself,
/// and the two actions that stop an account or move it to another plan. Every route here is behind
/// the administrator policy, so a member cannot reach any of it, and every refusal is a problem
/// document with a code rather than a sentence.
/// </summary>
internal static class AdminRoutes
{
    internal static IEndpointRouteBuilder MapAdminRoutes(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var admin = app.MapGroup("/api/admin").RequireAuthorization(AccountPolicies.Administrator);

        admin.MapGet("/accounts", ListAsync);
        admin.MapGet("/accounts/overview", OverviewAsync);
        admin.MapGet("/accounts/{accountId:guid}", AccountAsync);
        admin.MapPost("/accounts/{accountId:guid}/suspend", (Guid accountId, HttpContext http, CallerAccessor callers, AccountService accounts, CancellationToken ct) =>
            ChangeStatusAsync(http, callers, accounts, accountId, AccountStatus.Suspended, ct));
        admin.MapPost("/accounts/{accountId:guid}/activate", (Guid accountId, HttpContext http, CallerAccessor callers, AccountService accounts, CancellationToken ct) =>
            ChangeStatusAsync(http, callers, accounts, accountId, AccountStatus.Active, ct));
        admin.MapPost("/accounts/{accountId:guid}/plan", AssignPlanAsync);
        admin.MapPost("/accounts/{accountId:guid}/plan/cancel", CancelPlanAsync);

        admin.MapGet("/plans", ListPlansAsync);
        admin.MapPost("/plans", CreatePlanAsync);
        admin.MapGet("/plans/{planId:guid}", GetPlanAsync);
        admin.MapPut("/plans/{planId:guid}", UpdatePlanAsync);
        admin.MapGet("/plans/{planId:guid}/events", PlanEventsAsync);

        return app;
    }

    private static async Task<IResult> ListAsync(AccountService accounts, CancellationToken ct)
    {
        var listed = await accounts.ListAsync(200, ct).ConfigureAwait(false);

        return Results.Ok(listed.Select(AccountDto.From).ToArray());
    }

    /// <summary>Every account with the plan it is on and what it has used, which is the admin list that matters.</summary>
    private static async Task<IResult> OverviewAsync(
        HttpContext http,
        PlanService plans,
        PlanCatalogSettings settings,
        CancellationToken ct)
    {
        var language = Languages.Resolve(http, settings);
        var overview = await plans.OverviewAsync(200, ct).ConfigureAwait(false);

        return Results.Ok(overview.Select(row => AdminAccountDto.From(row, language, settings)).ToArray());
    }

    /// <summary>One account's subscription and the facts behind it.</summary>
    private static async Task<IResult> AccountAsync(
        Guid accountId,
        HttpContext http,
        AccountService accounts,
        PlanService plans,
        PlanCatalogSettings settings,
        CancellationToken ct)
    {
        var account = await accounts.FindAsync(accountId, ct).ConfigureAwait(false);

        if (account is null)
        {
            return Problems.Of(
                http,
                StatusCodes.Status404NotFound,
                ErrorCodes.AccountNotFound,
                "No account has that id.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["accountId"] = accountId });
        }

        var language = Languages.Resolve(http, settings);
        var view = await plans.SubscriptionForAsync(accountId, ct).ConfigureAwait(false);
        var events = await plans.SubscriptionEventsAsync(accountId, 50, ct).ConfigureAwait(false);

        return Results.Ok(new SubscriptionDetailDto(
            PlanDto.From(view.Plan, language, settings),
            SubscriptionDto.From(view),
            events.Select(SubscriptionEventDto.From).ToArray()));
    }

    private static async Task<IResult> ChangeStatusAsync(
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
            StatusChangeOutcome.NotFound => Problems.Of(
                http,
                StatusCodes.Status404NotFound,
                ErrorCodes.AccountNotFound,
                change.Message,
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["accountId"] = accountId }),
            StatusChangeOutcome.SelfSuspension => Problems.Of(
                http,
                StatusCodes.Status403Forbidden,
                ErrorCodes.SelfSuspension,
                change.Message,
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["accountId"] = accountId }),
            _ => Problems.Of(
                http,
                StatusCodes.Status403Forbidden,
                ErrorCodes.AccountForbidden,
                change.Message,
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["accountId"] = accountId }),
        };
    }

    private static async Task<IResult> AssignPlanAsync(
        Guid accountId,
        AssignPlanRequestDto request,
        HttpContext http,
        CallerAccessor callers,
        PlanService plans,
        PlanCatalogSettings settings,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var caller = await callers.RequireAsync(http, ct).ConfigureAwait(false);

        var outcome = await plans
            .AssignAsync(caller, accountId, request.PlanCode ?? string.Empty, request.PeriodStart, request.PeriodEnd, request.Note, ct)
            .ConfigureAwait(false);

        if (outcome.Refusal is { } refusal)
        {
            return Problems.From(http, refusal, StatusFor(refusal.Code));
        }

        var view = await plans.SubscriptionForAsync(accountId, ct).ConfigureAwait(false);

        return Results.Ok(SubscriptionDto.From(view));
    }

    private static async Task<IResult> CancelPlanAsync(
        Guid accountId,
        CancelSubscriptionRequestDto? request,
        HttpContext http,
        CallerAccessor callers,
        PlanService plans,
        CancellationToken ct)
    {
        var caller = await callers.RequireAsync(http, ct).ConfigureAwait(false);

        var outcome = await plans.CancelAsync(caller, accountId, request?.Note, ct).ConfigureAwait(false);

        if (outcome.Refusal is { } refusal)
        {
            return Problems.From(http, refusal, StatusFor(refusal.Code));
        }

        var view = await plans.SubscriptionForAsync(accountId, ct).ConfigureAwait(false);

        return Results.Ok(SubscriptionDto.From(view));
    }

    private static async Task<IResult> ListPlansAsync(
        HttpContext http,
        PlanService plans,
        PlanCatalogSettings settings,
        bool? includeInactive,
        CancellationToken ct)
    {
        var language = Languages.Resolve(http, settings);
        var listed = await plans.ListAsync(includeInactive ?? true, ct).ConfigureAwait(false);

        return Results.Ok(listed.Select(plan => PlanDto.From(plan, language, settings)).ToArray());
    }

    private static async Task<IResult> GetPlanAsync(
        Guid planId,
        HttpContext http,
        PlanService plans,
        PlanCatalogSettings settings,
        CancellationToken ct)
    {
        var plan = await plans.FindAsync(planId, ct).ConfigureAwait(false);

        return plan is null
            ? Problems.Of(
                http,
                StatusCodes.Status404NotFound,
                ErrorCodes.PlanNotFound,
                "No plan has that id.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["planId"] = planId })
            : Results.Ok(PlanDto.From(plan, Languages.Resolve(http, settings), settings));
    }

    private static async Task<IResult> CreatePlanAsync(
        PlanWriteRequestDto request,
        HttpContext http,
        CallerAccessor callers,
        PlanService plans,
        PlanCatalogSettings settings,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var caller = await callers.RequireAsync(http, ct).ConfigureAwait(false);

        if (ToDraft(request, existing: null) is not { } draft)
        {
            return Problems.Of(
                http,
                StatusCodes.Status400BadRequest,
                ErrorCodes.PlanInvalid,
                "A new plan needs a code, a price, a currency, an interval, its quotas and at least the default language's name.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["field"] = "required", ["reason"] = "required" });
        }

        var outcome = await plans.CreateAsync(draft, caller, ct).ConfigureAwait(false);

        if (outcome.Refusal is { } refusal)
        {
            return Problems.From(http, refusal, StatusFor(refusal.Code));
        }

        var created = outcome.Plan!;

        return Results.Created(
            $"/api/admin/plans/{created.Id:D}",
            PlanDto.From(created, Languages.Resolve(http, settings), settings));
    }

    /// <summary>
    /// Edits a plan. A member the request leaves out keeps its current value, so a screen that only
    /// changes the quotas does not have to restate the price; the code is never editable.
    /// </summary>
    private static async Task<IResult> UpdatePlanAsync(
        Guid planId,
        PlanWriteRequestDto request,
        HttpContext http,
        CallerAccessor callers,
        PlanService plans,
        PlanCatalogSettings settings,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var caller = await callers.RequireAsync(http, ct).ConfigureAwait(false);

        var existing = await plans.FindAsync(planId, ct).ConfigureAwait(false);

        if (existing is null)
        {
            return Problems.Of(
                http,
                StatusCodes.Status404NotFound,
                ErrorCodes.PlanNotFound,
                "No plan has that id.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["planId"] = planId });
        }

        if (ToDraft(request, existing) is not { } draft)
        {
            return Problems.Of(
                http,
                StatusCodes.Status400BadRequest,
                ErrorCodes.PlanInvalid,
                "A plan needs a price, a currency, an interval and its quotas.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["field"] = "required", ["reason"] = "required" });
        }

        var outcome = await plans.UpdateAsync(planId, draft, caller, ct).ConfigureAwait(false);

        return outcome.Refusal is { } refusal
            ? Problems.From(http, refusal, StatusFor(refusal.Code))
            : Results.Ok(PlanDto.From(outcome.Plan!, Languages.Resolve(http, settings), settings));
    }

    private static async Task<IResult> PlanEventsAsync(
        Guid planId,
        HttpContext http,
        PlanService plans,
        CancellationToken ct)
    {
        var plan = await plans.FindAsync(planId, ct).ConfigureAwait(false);

        if (plan is null)
        {
            return Problems.Of(
                http,
                StatusCodes.Status404NotFound,
                ErrorCodes.PlanNotFound,
                "No plan has that id.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["planId"] = planId });
        }

        var events = await plans.PlanEventsAsync(planId, 50, ct).ConfigureAwait(false);

        return Results.Ok(events.Select(PlanEventDto.From).ToArray());
    }

    /// <summary>
    /// Reads the request into a draft. On an edit, an omitted member keeps the plan's current value;
    /// on a create there is nothing to keep, so an omitted member refuses the write.
    /// </summary>
    private static PlanDraft? ToDraft(PlanWriteRequestDto request, PlanRecord? existing)
    {
        var price = request.Price ?? existing?.PriceAmount;
        var currency = request.Currency ?? existing?.Currency;
        var interval = ParseInterval(request.Interval) ?? existing?.Interval;
        var quota = request.Quotas is null
            ? existing?.Quota
            : new PlanQuota(
                request.Quotas.SearchesPerHour ?? existing?.Quota.SearchesPerHour ?? 0,
                request.Quotas.SearchesPerDay ?? existing?.Quota.SearchesPerDay ?? 0,
                request.Quotas.DownloadsPerDay ?? existing?.Quota.DownloadsPerDay ?? 0);
        var translations = request.Translations is null
            ? existing?.Translations
            : request.Translations
                .Select(translation => new PlanTranslation(
                    translation.Language ?? string.Empty,
                    translation.Name ?? string.Empty,
                    translation.Description ?? string.Empty))
                .ToArray();

        if (price is null || currency is null || interval is null || quota is null || translations is null || translations.Count == 0)
        {
            return null;
        }

        return new PlanDraft(
            request.Code ?? existing?.Code ?? string.Empty,
            price.Value,
            currency,
            interval.Value,
            quota,
            request.Order ?? existing?.Order ?? 0,
            request.IsActive ?? existing?.IsActive ?? true,
            translations);
    }

    private static PlanInterval? ParseInterval(string? interval) =>
        Enum.TryParse<PlanInterval>(interval, ignoreCase: true, out var parsed) ? parsed : null;

    /// <summary>The status a refusal's code maps to, so a code is not answered with the wrong kind of failure.</summary>
    private static int StatusFor(string code) => code switch
    {
        ErrorCodes.PlanNotFound => StatusCodes.Status404NotFound,
        ErrorCodes.AccountNotFound => StatusCodes.Status404NotFound,
        ErrorCodes.SubscriptionNotFound => StatusCodes.Status404NotFound,
        ErrorCodes.PlanCodeTaken => StatusCodes.Status409Conflict,
        ErrorCodes.PlanCodeImmutable => StatusCodes.Status409Conflict,
        ErrorCodes.PlanFreePlanRequired => StatusCodes.Status409Conflict,
        ErrorCodes.PlanFreePlanPriced => StatusCodes.Status409Conflict,
        ErrorCodes.SubscriptionPlanInactive => StatusCodes.Status409Conflict,
        _ => StatusCodes.Status400BadRequest,
    };
}
