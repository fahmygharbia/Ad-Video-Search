using AdVideoSearch.Domain.Jobs;
using System.Net;
using System.Net.Http.Headers;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>How a transfer ended, as the relay reports it to whoever asked for it.</summary>
public enum TransferOutcome
{
    /// <summary>Every byte arrived and the size check passed.</summary>
    Complete = 1,

    /// <summary>The batch paused it. The partial file is kept, so a resume continues from its bytes.</summary>
    Paused = 2,

    /// <summary>The transfer failed; the partial file is gone and the job says why.</summary>
    Failed = 3,

    /// <summary>
    /// Someone else settled the job while the transfer was running: the sweeper expired it, or the
    /// user cancelled it. The transfer writes no state of its own.
    /// </summary>
    Superseded = 4,

    /// <summary>The partial file was discarded and the transfer starts again once, inside itself.</summary>
    Restarted = 5,
}

/// <summary>The result of one transfer, with the sentence a caller can show when it failed.</summary>
public sealed record TransferResult(TransferOutcome Outcome, string? Fault = null);

/// <summary>
/// What a batch asks its transfers to check: whether the user paused. A pause is a request the
/// transfer honours between chunks, not a cancellation, because the file has to survive it.
/// </summary>
public interface IPauseSignal
{
    bool IsPaused { get; }
}

/// <summary>A transfer that is never paused, for the single-item path.</summary>
public sealed class NoPause : IPauseSignal
{
    public static NoPause Instance { get; } = new();

    private NoPause()
    {
    }

    public bool IsPaused => false;
}

/// <summary>
/// The transfer itself (design 8.2, 8.3): write the body to the job's partial file, resume from the
/// byte count on disk with a Range request when the source supports one, and settle the job through
/// <see cref="JobSettlement"/> so the state change and the deletion are one step.
/// </summary>
public sealed class MediaRelay
{
    private const int MaxAttempts = 2;

    private readonly TempFileStore _files;
    private readonly DownloadJobStore _jobs;
    private readonly JobSettlement _settlement;
    private readonly HttpClient _http;
    private readonly TimeProvider _clock;

    public MediaRelay(
        TempFileStore files,
        DownloadJobStore jobs,
        JobSettlement settlement,
        HttpClient http,
        TimeProvider clock)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _settlement = settlement ?? throw new ArgumentNullException(nameof(settlement));
        _http = http ?? throw new ArgumentNullException(nameof(http));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    /// <summary>Raised after a job is done and its file is gone, which is criterion 1's order.</summary>
    public event EventHandler<DownloadJob>? Completed;

    /// <summary>
    /// Runs one job to completion and deletes the file as part of that. The completion event is
    /// published only when this transfer won the job's final transition, so a transfer that the
    /// sweeper overtook reports nothing at all.
    /// </summary>
    public async Task RunAsync(DownloadJob job, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);

        var result = await RunToFileAsync(job, NoPause.Instance, ct).ConfigureAwait(false);

        if (result.Outcome is TransferOutcome.Complete && _settlement.TryComplete(job.Id))
        {
            Completed?.Invoke(this, job);
        }
    }

    /// <summary>
    /// Runs one job into its temporary file and leaves the file there for the caller to consume
    /// (design 8.5). A batch uses this: the archive copies the file into its entry and deletes it.
    /// The job is <see cref="JobState.Ready"/> when this returns Complete, which is the only state
    /// in which a finished transfer legitimately still owns a file.
    /// </summary>
    public async Task<TransferResult> RunToFileAsync(DownloadJob job, IPauseSignal pause, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(pause);

        if (!_settlement.TryStart(job.Id))
        {
            // Someone settled it before this transfer claimed it: a swept file, a cancel, a second
            // caller. There is nothing to do and no state to write.
            return new TransferResult(TransferOutcome.Superseded, job.LastFault);
        }

        try
        {
            var attempt = 0;

            while (attempt < MaxAttempts)
            {
                attempt++;
                _jobs.Update(job.Id, current => current.Attempts = attempt);

                var result = await TransferAsync(job, client: null, pause, ct).ConfigureAwait(false);

                switch (result.Outcome)
                {
                    case TransferOutcome.Complete:
                        return _settlement.TryReady(job.Id)
                            ? result
                            : new TransferResult(TransferOutcome.Superseded, job.LastFault);

                    case TransferOutcome.Restarted:
                        continue;

                    case TransferOutcome.Paused:
                        _settlement.TryPause(job.Id);

                        return result;

                    default:
                        _settlement.TryFail(job.Id, result.Fault ?? "incomplete file");

                        return result;
                }
            }

            _settlement.TryFail(job.Id, "incomplete file");

            return new TransferResult(TransferOutcome.Failed, "incomplete file");
        }
        catch (OperationCanceledException)
        {
            // A cancel is a deletion trigger. It only wins while the job is still transferring, so a
            // pause that already parked the job keeps its file.
            _settlement.TryCancelRunning(job.Id);

            throw;
        }
    }

    /// <summary>
    /// Runs one job with the caller's stream attached (design 8.3): the bytes go to the temporary
    /// file and to the client as they arrive, so the client's progress is the transfer's own byte
    /// count rather than a guess. The file is deleted before the job is Done.
    /// </summary>
    public async Task<long> RunToClientAsync(DownloadJob job, Stream client, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(client);

        if (!_settlement.TryStart(job.Id))
        {
            throw new InvalidOperationException($"Job {job.Id:D} cannot start from {job.State}.");
        }

        try
        {
            var result = await TransferAsync(job, client, NoPause.Instance, ct).ConfigureAwait(false);

            if (result.Outcome is TransferOutcome.Complete)
            {
                if (_settlement.TryComplete(job.Id))
                {
                    Completed?.Invoke(this, job);
                }
            }
            else if (result.Outcome is TransferOutcome.Failed)
            {
                _settlement.TryFail(job.Id, result.Fault ?? "incomplete file");
            }
        }
        catch (OperationCanceledException)
        {
            _settlement.TryCancelRunning(job.Id);

            throw;
        }
        catch (IOException)
        {
            // The reader went away mid-transfer. The file is still deleted, and the job says why.
            _settlement.TryAbandon(job.Id, "the reader disconnected");

            throw;
        }

        return _jobs.Find(job.Id)?.BytesWritten ?? 0;
    }

    private async Task<TransferResult> TransferAsync(
        DownloadJob job,
        Stream? client,
        IPauseSignal pause,
        CancellationToken ct)
    {
        var offset = _files.Length(job.TempPath);

        using var request = new HttpRequestMessage(HttpMethod.Get, job.MediaUrl);

        // A resume asks for a range only where the platform said it honours one (design 8.3). A
        // source that does not support ranges is restarted instead of being asked and refused.
        if (offset > 0 && job.SupportsRange)
        {
            request.Headers.Range = new RangeHeaderValue(offset, null);
        }

        using var response = await _http
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.Forbidden && job.Attempts < MaxAttempts)
        {
            // One re-resolve and one retry is the API layer's job; here a 403 is a failed item.
            return new TransferResult(TransferOutcome.Failed, "media link expired");
        }

        if (!response.IsSuccessStatusCode)
        {
            return new TransferResult(TransferOutcome.Failed, $"upstream {response.StatusCode}");
        }

        var restart = false;

        if (offset > 0)
        {
            if (response.StatusCode == HttpStatusCode.OK)
            {
                // A full body appended to a partial file is a corrupt video: start over once.
                _files.Truncate(job.TempPath);
                offset = 0;
                restart = true;
            }
            else if (response.StatusCode != HttpStatusCode.PartialContent)
            {
                return new TransferResult(TransferOutcome.Failed, "range not honoured");
            }
        }

        var expected = response.Content.Headers.ContentLength is { } length
            ? (long?)(offset + length)
            : null;

        _jobs.Update(job.Id, current => current.BytesExpected = expected);

        var paused = false;

        await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var destination = _files.OpenAppend(job.TempPath))
        {
            var buffer = new byte[64 * 1024];
            long written = offset;

            while (true)
            {
                if (pause.IsPaused)
                {
                    // Pause between chunks: everything written so far is flushed and stays, and the
                    // resume starts from this byte count.
                    await destination.FlushAsync(ct).ConfigureAwait(false);
                    paused = true;

                    break;
                }

                var read = await source.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                await destination.FlushAsync(ct).ConfigureAwait(false);

                if (client is not null)
                {
                    await client.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    await client.FlushAsync(ct).ConfigureAwait(false);
                }

                written += read;
                var total = written;
                _jobs.Update(job.Id, current => current.BytesWritten = total);

                if (client is null)
                {
                    // A server-driven transfer has no client read to measure, so its own writes are
                    // the heartbeat the abandonment detector reads (criterion 4).
                    _jobs.MarkClientRead(job.Id, _clock.GetUtcNow());
                }

                if (job.State is not JobState.Running)
                {
                    // The sweeper or a cancel settled this job while the body was arriving. The
                    // bytes stop here and no state is written on top of the winner's.
                    return new TransferResult(TransferOutcome.Superseded, job.LastFault);
                }
            }
        }

        if (paused)
        {
            return new TransferResult(TransferOutcome.Paused);
        }

        var final = _files.Length(job.TempPath);

        if (expected is not null && final != expected)
        {
            _files.Truncate(job.TempPath);
            _jobs.Update(job.Id, current =>
            {
                current.BytesWritten = 0;
                current.LastFault = "incomplete file";
            });

            return new TransferResult(TransferOutcome.Restarted, "incomplete file");
        }

        if (restart && client is not null)
        {
            // Bytes have already left for the caller, so a restart would deliver a corrupt file.
            return new TransferResult(TransferOutcome.Failed, "range not honoured");
        }

        // A restart truncated the partial file and this attempt wrote the whole body from zero, so
        // the file is complete. Retrying again would truncate it a second time, which is why a
        // source without range support could never finish a resumed item before.
        return new TransferResult(TransferOutcome.Complete);
    }
}
