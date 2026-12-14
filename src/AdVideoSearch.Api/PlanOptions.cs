using AdVideoSearch.Domain.Billing;
using System.ComponentModel.DataAnnotations;
using AdVideoSearch.Application.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Api;

/// <summary>
/// The plan catalogue's configuration: the languages a plan must be readable in, which one is the
/// default, and the free plan a database is seeded with. The numbers here are read once, when the
/// free plan is created; after that the plan row is the truth and a settings change is not an
/// allowance change.
/// </summary>
public sealed class PlanOptions
{
    public const string SectionName = "Plans";

    /// <summary>
    /// The languages a plan must be readable in. Empty by default because configuration binds an
    /// array by adding to it: a default here would arrive twice and be refused as a duplicate.
    /// </summary>
    public string[] SupportedLanguages { get; set; } = [];

    public string DefaultLanguage { get; set; } = "en";

    public string FreePlanCode { get; set; } = "free";

    public FreePlanOptions Free { get; set; } = new();

    /// <summary>Fails the deploy on a catalogue that would leave a plan unreadable or the fallback missing.</summary>
    public void Validate()
    {
        if (SupportedLanguages.Length == 0)
        {
            throw new InvalidOperationException($"{SectionName}:SupportedLanguages must name at least one language.");
        }

        if (SupportedLanguages.Any(language => !IsLanguage(language)))
        {
            throw new InvalidOperationException($"{SectionName}:SupportedLanguages must be two or three lowercase letters, such as en or ar.");
        }

        if (SupportedLanguages.Distinct(StringComparer.Ordinal).Count() != SupportedLanguages.Length)
        {
            throw new InvalidOperationException($"{SectionName}:SupportedLanguages names the same language twice.");
        }

        if (!SupportedLanguages.Contains(DefaultLanguage, StringComparer.Ordinal))
        {
            throw new InvalidOperationException($"{SectionName}:DefaultLanguage must be one of {SectionName}:SupportedLanguages.");
        }

        if (!IsCode(FreePlanCode))
        {
            throw new InvalidOperationException($"{SectionName}:FreePlanCode must be a lowercase code such as free.");
        }

        if (Free.Translations.Length == 0)
        {
            throw new InvalidOperationException($"{SectionName}:Free:Translations must name the free plan in at least the default language.");
        }

        if (Free.Translations.Any(translation => string.IsNullOrWhiteSpace(translation.Name)))
        {
            throw new InvalidOperationException($"{SectionName}:Free:Translations: every translation needs a name.");
        }

        if (Free.Translations.Any(translation => !SupportedLanguages.Contains(translation.Language, StringComparer.Ordinal)))
        {
            throw new InvalidOperationException($"{SectionName}:Free:Translations names a language that is not supported.");
        }

        if (!Free.Translations.Any(translation => string.Equals(translation.Language, DefaultLanguage, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException($"{SectionName}:Free:Translations must include the default language.");
        }

        if (!new PlanQuota(Free.SearchesPerHour, Free.SearchesPerDay, Free.DownloadsPerDay).IsValid)
        {
            throw new InvalidOperationException($"{SectionName}:Free: the free plan's quotas must be between {PlanQuota.Minimum} and {PlanQuota.Maximum}.");
        }

        if (!Enum.TryParse<PlanInterval>(Free.Interval, ignoreCase: true, out _))
        {
            throw new InvalidOperationException($"{SectionName}:Free:Interval must be Month or Year.");
        }
    }

    public PlanCatalogSettings ToSettings() => new(SupportedLanguages, DefaultLanguage, FreePlanCode);

    public FreePlanSeed ToSeed() => new(
        FreePlanCode,
        Free.Currency,
        Enum.Parse<PlanInterval>(Free.Interval, ignoreCase: true),
        Free.Order,
        new PlanQuota(Free.SearchesPerHour, Free.SearchesPerDay, Free.DownloadsPerDay),
        Free.Translations
            .Select(translation => new PlanTranslation(translation.Language, translation.Name, translation.Description))
            .ToArray());

    private static bool IsLanguage(string? language) =>
        language is { Length: >= 2 and <= 3 } && language.All(character => character is >= 'a' and <= 'z');

    private static bool IsCode(string? code) =>
        code is { Length: >= 2 and <= 32 }
        && code[0] is >= 'a' and <= 'z'
        && code.All(character => character is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
}

/// <summary>The free plan a fresh database is seeded with, which is where this product's original numbers now live.</summary>
public sealed class FreePlanOptions
{
    [Required(AllowEmptyStrings = false)]
    public string Currency { get; set; } = "USD";

    public string Interval { get; set; } = "Month";

    public int Order { get; set; }

    [Range(1, 1_000_000)]
    public int SearchesPerHour { get; set; } = 20;

    [Range(1, 1_000_000)]
    public int SearchesPerDay { get; set; } = 40;

    [Range(1, 1_000_000)]
    public int DownloadsPerDay { get; set; } = 30;

    public PlanTranslationOptions[] Translations { get; set; } = [];
}

/// <summary>One language's name and description for a plan.</summary>
public sealed class PlanTranslationOptions
{
    [Required(AllowEmptyStrings = false)]
    public string Language { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;
}
