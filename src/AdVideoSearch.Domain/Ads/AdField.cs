namespace AdVideoSearch.Domain.Ads;

/// <summary>
/// The card fields a source may not expose. This is the key of the capability map
/// (design 4.3): the Angular app renders "not available on Meta" from this map and never
/// from source-specific code. Fields a card cannot do without are absent here.
/// </summary>
public enum AdField
{
    AdId = 1,
    Title = 2,
    BodyText = 3,
    ThumbnailUrl = 4,
    FirstShown = 5,
    LastShown = 6,
    IsActive = 7,
    Duration = 8,
    LanguageCode = 9,
    Countries = 10,
    Engagement = 11,
    CtaLabel = 12,
    DestinationDomain = 13,
}
