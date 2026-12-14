namespace AdVideoSearch.Tests.Relay.Support;

/// <summary>
/// The browser's end of a streamed archive: write-only, never seekable, and able to break on
/// command so an abandoned download can be aimed at an exact entry.
/// </summary>
internal sealed class RecordingStream : Stream
{
    private readonly MemoryStream _buffer = new();

    /// <summary>Called before each write; returning true makes the write fail like a dropped client.</summary>
    public Func<long, bool>? Break { get; init; }

    /// <summary>Called after each successful write, with the byte count so far.</summary>
    public Action<long>? Written { get; init; }

    public long Length2 => _buffer.Length;

    public byte[] ToArray() => _buffer.ToArray();

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => _buffer.Length;

    public override long Position
    {
        get => _buffer.Length;
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) =>
        Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        if (Break is { } stop && stop(_buffer.Length))
        {
            throw new IOException("The client went away.");
        }

        _buffer.Write(buffer);
        Written?.Invoke(_buffer.Length);
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        Write(buffer.Span);

        return ValueTask.CompletedTask;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _buffer.Dispose();
        }

        base.Dispose(disposing);
    }
}
