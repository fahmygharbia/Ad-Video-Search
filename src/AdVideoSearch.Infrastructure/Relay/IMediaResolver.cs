using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// What an adapter hands the relay when a job starts (design 8.1), reduced to the facts the relay
/// needs. The relay never references an adapter: the API implements this over the source registry,
/// which is what keeps the transfer free of source knowledge and keeps the design's dependency rule
/// (relay to domain only) true.
/// </summary>
public sealed record ResolvedMedia
{
    public ResolvedMedia(Uri url, string contentType, bool supportsRange, DateTimeOffset? expiresAt)
    {
        ArgumentNullException.ThrowIfNull(url);

        if (!url.IsAbsoluteUri)
        {
            throw new ArgumentException("Resolved media needs an absolute URL.", nameof(url));
        }

        if (string.IsNullOrWhiteSpace(contentType))
        {
            throw new ArgumentException("Resolved media needs a content type.", nameof(contentType));
        }

        Url = url;
        ContentType = contentType;
        SupportsRange = supportsRange;
        ExpiresAt = expiresAt;
    }

    public Uri Url { get; }

    public string ContentType { get; }

    public bool SupportsRange { get; }

    public DateTimeOffset? ExpiresAt { get; }
}

/// <summary>
/// Resolves the media for one ad at job start, never at queue time (design 8.1): a signed URL held
/// from queue time is dead by the time a 20-item batch reaches item 15.
/// </summary>
public interface IMediaResolver
{
    Task<ResolvedMedia> ResolveAsync(AdRef adRef, CancellationToken ct);
}

/// <summary>
/// The source will not hand over a file for this ad, with the sentence the user reads. It is the
/// labelled gap of design 4.4 (NotSupported), not a failure.
/// </summary>
public sealed class MediaNotAvailableException : Exception
{
    public MediaNotAvailableException(string message)
        : base(message)
    {
    }

    public MediaNotAvailableException()
    {
    }

    public MediaNotAvailableException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
