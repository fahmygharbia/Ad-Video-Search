namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// A plan's name and description in one language. The product ships in Arabic, English and Spanish,
/// so the text is a row per language rather than a column that would have to be migrated to add a
/// fourth.
/// </summary>
public sealed class PlanTranslationRow
{
    public Guid PlanId { get; set; }

    public string Language { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public PlanRow? Plan { get; set; }
}
