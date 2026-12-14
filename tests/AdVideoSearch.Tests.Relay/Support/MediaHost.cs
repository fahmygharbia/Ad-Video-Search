using System.Net;
using System.Net.Http.Headers;

namespace AdVideoSearch.Tests.Relay.Support;

/// <summary>
/// A recorded media host: it serves the bytes the relay is asked for, honours or ignores Range on
/// demand, and can stall mid-body so the deletion triggers can be tested while a stream is open.
/// </summary>
internal sealed class MediaHost : HttpMessageHandler
{
    private readonly byte[] _body;

    public MediaHost(byte[] body) => _body = body;

    public List<string?> RangeHeaders { get; } = [];

    public bool HonourRange { get; init; } = true;

    /// <summary>How long the stream waits before each chunk; a long wait stalls the transfer.</summary>
    public TimeSpan ChunkDelay { get; init; } = TimeSpan.Zero;

    public int ChunkSize { get; init; } = 4096;

    public HttpStatusCode Status { get; init; } = HttpStatusCode.OK;

    public int Requests => RangeHeaders.Count;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        RangeHeaders.Add(request.Headers.Range?.ToString());

        if (Status is not (HttpStatusCode.OK or HttpStatusCode.PartialContent))
        {
            return new HttpResponseMessage(Status);
        }

        var offset = 0;

        if (HonourRange && request.Headers.Range?.Ranges.FirstOrDefault()?.From is { } from)
        {
            offset = (int)from;
        }

        var slice = _body[offset..];

        var response = new HttpResponseMessage(
            offset > 0 ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
        {
            Content = new StreamContent(new ChunkedStream(slice, ChunkSize, ChunkDelay, cancellationToken)),
        };

        response.Content.Headers.ContentLength = slice.Length;

        if (offset > 0)
        {
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(offset, _body.Length - 1, _body.Length);
        }

        await Task.Yield();

        return response;
    }

    /// <summary>Bytes handed out chunk by chunk, with an optional delay before each one.</summary>
    private sealed class ChunkedStream : Stream
    {
        private readonly byte[] _data;
        private readonly int _chunk;
        private readonly TimeSpan _delay;
        private readonly CancellationToken _ct;
        private int _position;

        public ChunkedStream(byte[] data, int chunk, TimeSpan delay, CancellationToken ct)
        {
            _data = data;
            _chunk = chunk;
            _delay = delay;
            _ct = ct;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => _data.Length;

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            ReadAsync(buffer.AsMemory(offset, count), _ct).AsTask().GetAwaiter().GetResult();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position >= _data.Length)
            {
                return 0;
            }

            if (_delay > TimeSpan.Zero)
            {
                await Task.Delay(_delay, cancellationToken).ConfigureAwait(false);
            }

            var take = Math.Min(Math.Min(_chunk, buffer.Length), _data.Length - _position);
            _data.AsMemory(_position, take).CopyTo(buffer);
            _position += take;

            return take;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
