namespace AdVideoSearch.Domain.Ads;

/// <summary>What a source can hand over for download (design 4.3).</summary>
public enum MediaAvailability
{
    /// <summary>An absolute URL to the media file itself.</summary>
    DirectFile = 1,

    /// <summary>A player or preview only. <c>ResolveMediaAsync</c> raises NotSupported.</summary>
    PreviewOnly = 2,

    /// <summary>No media at all.</summary>
    None = 3,
}
