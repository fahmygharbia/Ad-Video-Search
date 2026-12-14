using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Ports;

/// <summary>What an adapter asks the shared fetcher for (design 5.5).</summary>
public sealed record UpstreamRequest
{
    public UpstreamRequest(
        SourceId source,
        SourceSurface surface,
        HttpMethod method,
        Uri url,
        string? formBody,
        string? contentType,
        IReadOnlyDictionary<string, string>? headers = null)
    {
        ArgumentNullException.ThrowIfNull(method);

        if (!url.IsAbsoluteUri)
        {
            throw new ArgumentException("An upstream request needs an absolute URL.", nameof(url));
        }

        Source = source;
        Surface = surface;
        Method = method;
        Url = url;
        FormBody = formBody;
        ContentType = contentType;
        Headers = headers ?? new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public SourceId Source { get; }

    public SourceSurface Surface { get; }

    public HttpMethod Method { get; }

    public Uri Url { get; }

    /// <summary>The form-encoded body, already encoded, or null for a GET.</summary>
    public string? FormBody { get; }

    public string? ContentType { get; }

    /// <summary>Headers the source needs on every call, such as Google's same-domain guard.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; }
}
