using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// One quota counter (design 9.2's <c>quota:{userId}:{window}</c>). The row is the window's whole
/// state: which user, which window, when it started, and what it has counted. The primary key is
/// the window, so two requests can only ever update the same row.
/// </summary>
public sealed class UsageCounterRow
{
    public Guid UserId { get; set; }

    public UsageWindow Window { get; set; }

    public DateTimeOffset WindowStart { get; set; }

    public int Searches { get; set; }

    public int Downloads { get; set; }
}
