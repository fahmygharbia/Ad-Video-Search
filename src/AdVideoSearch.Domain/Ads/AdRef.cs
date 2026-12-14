using AdVideoSearch.Domain.Sources;

namespace AdVideoSearch.Domain.Ads;

/// <summary>
/// A reference to one ad on one surface, by its internal key. A download job stores this and
/// nothing else, so a signed media URL is never held at queue time (design 8.1).
/// </summary>
public sealed record AdRef
{
    public AdRef(SourceId source, SourceSurface surface, string internalKey)
    {
        if (string.IsNullOrWhiteSpace(internalKey))
        {
            throw new ArgumentException("An ad reference needs its internal key.", nameof(internalKey));
        }

        Source = source;
        Surface = surface;
        InternalKey = internalKey;
    }

    public SourceId Source { get; }

    public SourceSurface Surface { get; }

    public string InternalKey { get; }
}
