namespace AdVideoSearch.Domain.Sources;

/// <summary>
/// The surface of a source a query targets. A source can own more than one surface
/// (design 5.4: TikTok ships the Creative Center and the EU library through one adapter),
/// so the pair <see cref="SourceId"/> + <see cref="SourceSurface"/> identifies a feed.
/// </summary>
public enum SourceSurface
{
    /// <summary>Meta Ad Library.</summary>
    AdLibrary = 1,

    /// <summary>Google Ads Transparency Center.</summary>
    TransparencyCenter = 2,

    /// <summary>TikTok Creative Center top ads.</summary>
    CreativeCenter = 3,

    /// <summary>TikTok EU ad library.</summary>
    Library = 4,
}
