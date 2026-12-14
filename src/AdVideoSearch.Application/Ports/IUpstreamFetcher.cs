namespace AdVideoSearch.Application.Ports;

/// <summary>
/// The one door every adapter's request goes through (design 5.5): the per-source token bucket,
/// the concurrency limit, the breaker and the request log all live behind it, so an adapter
/// cannot make an unaccounted request.
/// </summary>
/// <remarks>
/// Design 3.1 puts this interface in AdVideoSearch.Application. Adapters may not reference
/// Application (design 3.2), so it lives in the contract assembly instead, where both an
/// adapter and its implementation can reach it.
/// </remarks>
public interface IUpstreamFetcher
{
    Task<UpstreamResponse> SendAsync(UpstreamRequest request, CancellationToken ct);
}
