using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// One plan (design 13, the paid model). It is a row rather than a setting because an administrator
/// defines plans at runtime, and because the numbers the quota gate enforces have to come from
/// somewhere a deploy cannot disagree with.
/// </summary>
public sealed class PlanRow
{
    public Guid Id { get; set; }

    /// <summary>The stable machine key. Unique, immutable once created, and never the display name.</summary>
    public string Code { get; set; } = string.Empty;

    public decimal PriceAmount { get; set; }

    public string Currency { get; set; } = "USD";

    public PlanInterval Interval { get; set; }

    public int SearchesPerHour { get; set; }

    public int SearchesPerDay { get; set; }

    public int DownloadsPerDay { get; set; }

    /// <summary>Where the plan sits in the order a buyer is shown. A number, so an administrator can insert one anywhere.</summary>
    public int Order { get; set; }

    public bool IsActive { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<PlanTranslationRow> Translations { get; set; } = [];

    public PlanQuota Quota => new(SearchesPerHour, SearchesPerDay, DownloadsPerDay);
}
