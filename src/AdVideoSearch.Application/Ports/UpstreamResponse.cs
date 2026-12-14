namespace AdVideoSearch.Application.Ports;

/// <summary>
/// One upstream answer as the fetcher saw it. The adapter classifies the status into a fault;
/// the fetcher only reports what came back (design 5.5, 4.4).
/// </summary>
public sealed record UpstreamResponse(int StatusCode, string Body, string? ContentType)
{
    public bool IsSuccess => StatusCode is >= 200 and < 300;
}
