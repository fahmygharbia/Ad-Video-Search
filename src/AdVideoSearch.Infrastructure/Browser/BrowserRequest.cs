namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// One document to fetch (design 3.1: POST /sessions/{id}/fetch returns the document HTML for a
/// URL). <see cref="DocumentMarker"/> is a string the caller knows only the real document carries;
/// without it a 200 from a wall page would look like success.
/// </summary>
public sealed record BrowserRequest
{
    public BrowserRequest(Uri url, string? documentMarker = null, TimeSpan? challengeTimeout = null)
    {
        ArgumentNullException.ThrowIfNull(url);

        if (!url.IsAbsoluteUri)
        {
            throw new ArgumentException("A browser request needs an absolute URL.", nameof(url));
        }

        Url = url;
        DocumentMarker = documentMarker;
        ChallengeTimeout = challengeTimeout;
    }

    public Uri Url { get; }

    /// <summary>A string only the intended document contains, such as the relay JSON key.</summary>
    public string? DocumentMarker { get; }

    /// <summary>Overrides the configured challenge window for one fetch.</summary>
    public TimeSpan? ChallengeTimeout { get; }
}

/// <summary>What one fetch produced: the document, how it was obtained, and what it cost.</summary>
public sealed record BrowserDocument(
    Uri RequestedUrl,
    Uri? FinalUrl,
    int StatusCode,
    string Html,
    int RequestsIssued,
    int RequestsAborted,
    bool ChallengeHandled,
    TimeSpan Elapsed);
