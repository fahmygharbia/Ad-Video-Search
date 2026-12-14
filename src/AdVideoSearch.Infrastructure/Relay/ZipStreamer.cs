using System.IO.Compression;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// Writes a zip archive straight into the response stream, entry by entry (design 8.5). The archive
/// is never assembled in memory and never written to our disk: each entry is copied out of its own
/// temporary file in 64 KB chunks and that file is deleted the moment the entry is written, so at no
/// point does a whole archive exist anywhere.
/// </summary>
public sealed class ZipStreamer
{
    private readonly TempFileStore _files;
    private readonly JobSettlement _settlement;

    public ZipStreamer(TempFileStore files, JobSettlement settlement)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _settlement = settlement ?? throw new ArgumentNullException(nameof(settlement));
    }

    /// <summary>Starts an archive on <paramref name="output"/>; dispose the writer to finish it.</summary>
    public ZipWriter Begin(Stream output)
    {
        ArgumentNullException.ThrowIfNull(output);

        return new ZipWriter(output, _files, _settlement);
    }
}

/// <summary>One archive being written into a stream.</summary>
public sealed class ZipWriter : IDisposable
{
    private const int ChunkSize = 64 * 1024;

    private readonly ZipArchive _archive;
    private readonly TempFileStore _files;
    private readonly JobSettlement _settlement;
    private bool _disposed;

    internal ZipWriter(Stream output, TempFileStore files, JobSettlement settlement)
    {
        _files = files;
        _settlement = settlement;

        // Create mode writes each entry as it is added and keeps no copy of what came before.
        _archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
    }

    /// <summary>Every entry name written so far, in order, which is what the tests assert on.</summary>
    public List<string> Entries { get; } = [];

    /// <summary>
    /// Copies one job's temporary file into an entry and deletes it immediately. Returns the byte
    /// count, or -1 when the file was already gone, which is a swept item and not an error.
    /// </summary>
    public async Task<long> AddFileAsync(string entryName, DownloadJob job, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryName);
        ArgumentNullException.ThrowIfNull(job);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_files.Exists(job.TempPath))
        {
            return -1;
        }

        var bytes = _files.Length(job.TempPath);

        var entry = _archive.CreateEntry(entryName, CompressionLevel.Fastest);
        entry.LastWriteTime = job.CreatedAt;

        await using (var entryStream = entry.Open())
        await using (var source = _files.OpenRead(job.TempPath))
        {
            var buffer = new byte[ChunkSize];
            int read;

            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await entryStream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
            }
        }

        Entries.Add(entryName);

        // The entry is written, so the file has done its job: it goes now, not at the end of the
        // archive. This is the step that keeps the batch at one temporary file per item.
        _settlement.TryComplete(job.Id);

        return bytes;
    }

    /// <summary>Writes a text entry, which is how the two manifests travel.</summary>
    public async Task AddTextAsync(string entryName, string text, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entryName);
        ArgumentNullException.ThrowIfNull(text);
        ObjectDisposedException.ThrowIf(_disposed, this);

        var entry = _archive.CreateEntry(entryName, CompressionLevel.Fastest);
        entry.LastWriteTime = DateTimeOffset.UtcNow;

        await using (var stream = entry.Open())
        await using (var writer = new StreamWriter(stream, leaveOpen: false))
        {
            await writer.WriteAsync(text.AsMemory(), ct).ConfigureAwait(false);
        }

        Entries.Add(entryName);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _archive.Dispose();
    }
}
