namespace AdVideoSearch.Domain.Accounts;

/// <summary>
/// The two windows a quota counter slides over (design 9.2: searches per hour, searches per day,
/// downloads per day).
/// </summary>
public enum UsageWindow
{
    Hour,
    Day,
}
