using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Billing;

/// <summary>
/// The catalogue's own rules: which languages a plan must be readable in, which one is the default,
/// and which plan code is the free fallback. All three are configuration, because they are product
/// decisions rather than code.
/// </summary>
public sealed record PlanCatalogSettings(
    IReadOnlyList<string> SupportedLanguages,
    string DefaultLanguage,
    string FreePlanCode);

/// <summary>
/// The free plan as it is created on a database that has none. The numbers are the ones this product
/// shipped with, and they are read once: after the row exists the plan row is the truth, so changing
/// a setting later changes nothing an account is held to.
/// </summary>
public sealed record FreePlanSeed(
    string Code,
    string Currency,
    PlanInterval Interval,
    int Order,
    PlanQuota Quota,
    IReadOnlyList<PlanTranslation> Translations);
