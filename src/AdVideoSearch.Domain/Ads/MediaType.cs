namespace AdVideoSearch.Domain.Ads;

/// <summary>The shape of the creative behind an ad card (design 4.2).</summary>
public enum MediaType
{
    Video = 1,
    Image = 2,
    Carousel = 3,

    /// <summary>
    /// A text-only creative. Google's Transparency Center reports TEXT as a creative format
    /// (measured 13 December 2026: creativeFormat enum 0 UNKNOWN, 1 TEXT, 2 IMAGE, 3 VIDEO),
    /// and design 4.2's three members had no home for it.
    /// </summary>
    Text = 4,
}
