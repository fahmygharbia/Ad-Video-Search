namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// What one account has used in the current windows. The usage meter renders this and nothing
/// else, so the numbers a user sees are the numbers the server enforces.
/// </summary>
public sealed record UsageSnapshot(
    int SearchesThisHour,
    int SearchesToday,
    int DownloadsToday,
    DateTimeOffset HourStartedAt,
    DateTimeOffset DayStartedAt)
{
    public static UsageSnapshot Empty(DateTimeOffset now) => new(0, 0, 0, now, now);
}
