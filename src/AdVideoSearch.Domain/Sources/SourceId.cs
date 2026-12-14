namespace AdVideoSearch.Domain.Sources;

/// <summary>
/// One member per platform the product searches. Adding a source starts here (design 4.5, step 1).
/// Values are explicit because they are persisted in job rows and health events (design 9.1).
/// </summary>
public enum SourceId
{
    Meta = 1,
    Google = 2,
    TikTok = 3,
}
