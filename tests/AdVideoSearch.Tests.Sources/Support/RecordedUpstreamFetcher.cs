using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Tests.Sources.Support;

/// <summary>
/// A fetcher that answers from recorded responses instead of the network, so an adapter test
/// exercises the real adapter, the real request builder and the real parser against a response
/// the platform actually returned.
/// </summary>
/// <remarks>
/// The responses are handed in as text. Design 3.1 puts fixture loading here too, but design 3.2
/// forbids <c>System.IO.File</c> outside the relay, and this assembly ships, so reading a fixture
/// file is the test project's job and this class only ever sees strings.
/// </remarks>
public sealed class RecordedUpstreamFetcher : IUpstreamFetcher
{
    private readonly Dictionary<string, Queue<UpstreamResponse>> _responses = new(StringComparer.Ordinal);

    public List<UpstreamRequest> Requests { get; } = [];

    /// <summary>Queues one recorded answer for a path, consumed in the order it was queued.</summary>
    public RecordedUpstreamFetcher Enqueue(string path, string body, int statusCode = 200)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (!_responses.TryGetValue(path, out var queue))
        {
            queue = new Queue<UpstreamResponse>();
            _responses[path] = queue;
        }

        queue.Enqueue(new UpstreamResponse(statusCode, body, "application/json"));

        return this;
    }

    public Task<UpstreamResponse> SendAsync(UpstreamRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        Requests.Add(request);

        if (!_responses.TryGetValue(request.Url.AbsolutePath, out var queue) || queue.Count == 0)
        {
            throw new InvalidOperationException(
                $"No recorded response left for {request.Url.AbsolutePath}. The adapter asked for one more call than the fixture set holds.");
        }

        return Task.FromResult(queue.Dequeue());
    }
}
