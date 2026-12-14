using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Application.Billing;
using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Api.Accounts;

/// <summary>The counters a plan grants.</summary>
public sealed record PlanQuotaDto(int SearchesPerHour, int SearchesPerDay, int DownloadsPerDay)
{
    public static PlanQuotaDto From(PlanQuota quota) => new(quota.SearchesPerHour, quota.SearchesPerDay, quota.DownloadsPerDay);
}

/// <summary>What a plan grants when an administrator writes it. A null member keeps the plan's current value.</summary>
public sealed record PlanQuotaWriteDto(int? SearchesPerHour, int? SearchesPerDay, int? DownloadsPerDay);

/// <summary>A plan's name and description in one language.</summary>
public sealed record PlanTranslationDto(string Language, string Name, string Description);

/// <summary>One language's text as an administrator writes it.</summary>
public sealed record PlanTranslationWriteDto(string? Language, string? Name, string? Description);

/// <summary>
/// A plan as the admin surface reads it: every translation, plus the one resolved for the language
/// this request asked for, so a screen has both what it shows and what it edits.
/// </summary>
public sealed record PlanDto(
    Guid Id,
    string Code,
    decimal Price,
    string Currency,
    string Interval,
    int Order,
    bool IsActive,
    bool IsFree,
    PlanQuotaDto Quotas,
    IReadOnlyList<PlanTranslationDto> Translations,
    string Language,
    string Name,
    string Description,
    IReadOnlyList<string> MissingLanguages)
{
    public static PlanDto From(PlanRecord plan, string language, PlanCatalogSettings settings)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(settings);

        var shown = plan.TranslationFor(language, settings.DefaultLanguage);

        return new PlanDto(
            plan.Id,
            plan.Code,
            plan.PriceAmount,
            plan.Currency,
            plan.Interval.ToString(),
            plan.Order,
            plan.IsActive,
            plan.IsFree,
            PlanQuotaDto.From(plan.Quota),
            plan.Translations.Select(translation => new PlanTranslationDto(translation.Language, translation.Name, translation.Description)).ToArray(),
            shown.Language,
            shown.Name,
            shown.Description,
            plan.MissingLanguages(settings.SupportedLanguages));
    }
}

/// <summary>What an administrator posts to create or edit a plan.</summary>
public sealed record PlanWriteRequestDto(
    string? Code,
    decimal? Price,
    string? Currency,
    string? Interval,
    int? Order,
    bool? IsActive,
    PlanQuotaWriteDto? Quotas,
    IReadOnlyList<PlanTranslationWriteDto>? Translations);

/// <summary>One recorded plan change.</summary>
public sealed record PlanEventDto(string Kind, string ActorEmail, DateTimeOffset OccurredAt, IReadOnlyDictionary<string, string> Changes)
{
    public static PlanEventDto From(PlanEventRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new PlanEventDto(record.Kind, record.ActorEmail, record.OccurredAt, record.Changes);
    }
}

/// <summary>
/// Where a subscription stands, as a screen reads it. <c>Status</c> is <c>None</c> when the account
/// has no subscription row at all, and it says <c>Lapsed</c> for a period that has run out even
/// before the system has recorded that it did.
/// </summary>
public sealed record SubscriptionDto(
    string PlanCode,
    string Status,
    bool IsFallback,
    string? FallbackReason,
    DateTimeOffset? PeriodStart,
    DateTimeOffset? PeriodEnd,
    string? ExternalReference,
    DateTimeOffset? UpdatedAt)
{
    public static SubscriptionDto From(SubscriptionView view)
    {
        ArgumentNullException.ThrowIfNull(view);

        return new SubscriptionDto(
            view.Plan.Code,
            StatusOf(view),
            view.IsFallback,
            view.FallbackReason,
            view.Subscription?.PeriodStart,
            view.Subscription?.PeriodEnd,
            view.Subscription?.ExternalReference,
            view.Subscription?.UpdatedAt);
    }

    private static string StatusOf(SubscriptionView view) => view.Subscription switch
    {
        null => "None",
        { Status: SubscriptionStatus.Active } when view.IsFallback => SubscriptionStatus.Lapsed.ToString(),
        { } subscription => subscription.Status.ToString(),
    };
}

/// <summary>One recorded subscription fact.</summary>
public sealed record SubscriptionEventDto(
    string Kind,
    string? FromPlanCode,
    string? ToPlanCode,
    string ActorEmail,
    string Source,
    DateTimeOffset OccurredAt,
    string? Note,
    string? ExternalReference)
{
    public static SubscriptionEventDto From(SubscriptionEventRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        return new SubscriptionEventDto(
            record.Kind.ToString(),
            record.FromPlanCode,
            record.ToPlanCode,
            record.ActorEmail,
            record.Source.ToString(),
            record.OccurredAt,
            record.Note,
            record.ExternalReference);
    }
}

/// <summary>The account's own view of its plan: the plan in its language, the subscription, and the limits in force.</summary>
public sealed record AccountSubscriptionDto(PlanDto Plan, SubscriptionDto Subscription, QuotaDto Limits);

/// <summary>One account on the admin list: who it is, the plan it is on, and what it has used.</summary>
public sealed record AdminAccountDto(AccountDto Account, PlanDto Plan, SubscriptionDto Subscription, QuotaDto Usage)
{
    public static AdminAccountDto From(AccountPlanOverview overview, string language, PlanCatalogSettings settings)
    {
        ArgumentNullException.ThrowIfNull(overview);

        var view = new SubscriptionView(overview.Plan, overview.Subscription, overview.IsFallback, overview.FallbackReason, default);

        return new AdminAccountDto(
            AccountDto.From(overview.Account),
            PlanDto.From(overview.Plan, language, settings),
            SubscriptionDto.From(view),
            QuotaDto.From(new UsageReport(overview.Usage, overview.Limits, default, default)));
    }
}

/// <summary>What an administrator posts to put an account on a plan.</summary>
public sealed record AssignPlanRequestDto(string? PlanCode, DateTimeOffset? PeriodStart, DateTimeOffset? PeriodEnd, string? Note);

/// <summary>What an administrator posts to end a subscription.</summary>
public sealed record CancelSubscriptionRequestDto(string? Note);

/// <summary>An account's subscription with the facts behind it.</summary>
public sealed record SubscriptionDetailDto(PlanDto Plan, SubscriptionDto Subscription, IReadOnlyList<SubscriptionEventDto> Events);

/// <summary>
/// Which language to answer in: the request's own choice first, then <c>Accept-Language</c>, then
/// the catalogue's default. A tag like <c>ar-EG</c> resolves to <c>ar</c>.
/// </summary>
internal static class Languages
{
    public static string Resolve(HttpContext http, PlanCatalogSettings settings)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(settings);

        var requested = http.Request.Query["language"].ToString();

        if (!string.IsNullOrWhiteSpace(requested) && TryMatch(requested, settings) is { } fromQuery)
        {
            return fromQuery;
        }

        var header = http.Request.Headers.AcceptLanguage.ToString();

        foreach (var candidate in header.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var tag = candidate.Split(';')[0];

            if (TryMatch(tag, settings) is { } fromHeader)
            {
                return fromHeader;
            }
        }

        return settings.DefaultLanguage;
    }

    private static string? TryMatch(string tag, PlanCatalogSettings settings)
    {
        var primary = tag.Trim().ToLowerInvariant().Split('-')[0];

        return settings.SupportedLanguages.FirstOrDefault(language => string.Equals(language, primary, StringComparison.Ordinal));
    }
}
