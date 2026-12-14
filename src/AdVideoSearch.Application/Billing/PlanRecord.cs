using AdVideoSearch.Application.Common;
using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Billing;

/// <summary>
/// One plan as everything outside storage sees it: the price and interval a buyer is offered, the
/// counters it grants, and its name and description in each language the product ships in.
/// </summary>
public sealed record PlanRecord(
    Guid Id,
    string Code,
    decimal PriceAmount,
    string Currency,
    PlanInterval Interval,
    PlanQuota Quota,
    int Order,
    bool IsActive,
    IReadOnlyList<PlanTranslation> Translations)
{
    /// <summary>A plan that costs nothing. The free plan is the fallback for every account without a paid one.</summary>
    public bool IsFree => PriceAmount == 0m;

    public PlanTranslation? Translation(string? language) =>
        string.IsNullOrWhiteSpace(language)
            ? null
            : Translations.FirstOrDefault(translation => string.Equals(translation.Language, language, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The translation to show for a language, falling back to the default language and then to
    /// whatever exists, so a plan is never rendered without a name.
    /// </summary>
    public PlanTranslation TranslationFor(string language, string defaultLanguage) =>
        Translation(language) ?? Translation(defaultLanguage) ?? Translations[0];

    /// <summary>The supported languages this plan has no text in, which the admin surface shows rather than hides.</summary>
    public IReadOnlyList<string> MissingLanguages(IReadOnlyList<string> supported) =>
        supported.Where(language => Translation(language) is null).ToArray();
}

/// <summary>
/// What an administrator writes when creating or editing a plan. The code is only read on create:
/// it is the stable machine key a client may hold, so editing a plan never changes it.
/// </summary>
public sealed record PlanDraft(
    string Code,
    decimal PriceAmount,
    string Currency,
    PlanInterval Interval,
    PlanQuota Quota,
    int Order,
    bool IsActive,
    IReadOnlyList<PlanTranslation> Translations);

/// <summary>A plan write, or the reason it was refused.</summary>
public sealed record PlanOutcome(PlanRecord? Plan, Refusal? Refusal)
{
    public static PlanOutcome Ok(PlanRecord plan) => new(plan, null);

    public static PlanOutcome Refused(Refusal refusal) => new(null, refusal);
}

/// <summary>One recorded plan change: what was done, by which administrator, and when.</summary>
public sealed record PlanEventRecord(
    Guid Id,
    Guid PlanId,
    string Kind,
    Guid? ActorAccountId,
    string ActorEmail,
    DateTimeOffset OccurredAt,
    IReadOnlyDictionary<string, string> Changes);
