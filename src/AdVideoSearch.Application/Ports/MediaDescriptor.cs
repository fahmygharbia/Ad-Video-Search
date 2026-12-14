namespace AdVideoSearch.Application.Ports;

/// <summary>
/// What a source hands over when it is time to download (design 8.1): an absolute URL, the
/// content type it expects, whether the host supports range requests, and when the link dies.
/// </summary>
public sealed record MediaDescriptor
{
    public MediaDescriptor(Uri url, string contentType, bool supportsRange, DateTimeOffset? expiresAt)
    {
        if (!url.IsAbsoluteUri)
        {
            throw new ArgumentException("A media descriptor needs an absolute URL.", nameof(url));
        }

        if (string.IsNullOrWhiteSpace(contentType))
        {
            throw new ArgumentException("A media descriptor needs a content type.", nameof(contentType));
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
