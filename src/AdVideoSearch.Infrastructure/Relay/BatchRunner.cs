using AdVideoSearch.Domain.Jobs;
using System.Globalization;
using System.Text;
using System.Text.Json;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// Drives one batch into one archive stream (design 8.5, M5). The queue is walked in order; each
/// item is resolved, transferred into its own temporary file, copied into the archive entry and
/// deleted the moment that entry is written; the manifests travel last so they can report what
/// actually arrived.
/// </summary>
/// <remarks>
/// Two behaviours here are decisions rather than transcriptions of the design, and both are stated
/// in the README:
/// <list type="bullet">
/// <item>A pause keeps every file. The item in flight is parked in <see cref="JobState.Paused"/>
/// with its bytes on disk, so the resume continues with a Range request where the source supports
/// one. The hour ceiling still applies to that file, because pausing does not stop the clock.</item>
/// <item>A zip cannot be resumed once bytes have reached the browser (design 8.5), so a retried
/// archive is a new archive. Its resume unit is the entry: an item already delivered in an earlier
/// attempt is skipped, and everything else is fetched again. The manifest names the attempt that
/// delivered each file, so the two archives can be read together.</item>
/// </list>
/// </remarks>
public sealed class BatchRunner
{
    public const string ManifestCsv = "manifest.csv";
    public const string ManifestJson = "manifest.json";

    private readonly IMediaResolver _resolver;
    private readonly MediaRelay _relay;
    private readonly DownloadJobStore _jobs;
    private readonly DiskBudget _budget;
    private readonly JobSettlement _settlement;
    private readonly TempFileStore _files;
    private readonly ZipStreamer _zips;
    private readonly TimeProvider _clock;
    private readonly RelayOptions _options;

    public BatchRunner(
        IMediaResolver resolver,
        MediaRelay relay,
        DownloadJobStore jobs,
        DiskBudget budget,
        JobSettlement settlement,
        TempFileStore files,
        ZipStreamer zips,
        TimeProvider clock,
        RelayOptions options)
    {
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _relay = relay ?? throw new ArgumentNullException(nameof(relay));
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _budget = budget ?? throw new ArgumentNullException(nameof(budget));
        _settlement = settlement ?? throw new ArgumentNullException(nameof(settlement));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _zips = zips ?? throw new ArgumentNullException(nameof(zips));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>Walks the queue into <paramref name="output"/> and returns the batch's final state.</summary>
    public async Task<BatchState> ArchiveAsync(BatchDownload batch, Stream output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(output);

        using var run = batch.BeginRun(ct);
        var token = run.Token;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var zip = _zips.Begin(output);

            foreach (var item in batch.Items)
            {
                token.ThrowIfCancellationRequested();

                // The entry is the resume unit: an item already written into an earlier archive is
                // not fetched twice.
                if (item.IsDelivered)
                {
                    continue;
                }

                var ready = await FetchAsync(batch, item, token).ConfigureAwait(false);

                if (!ready)
                {
                    continue;
                }

                var name = UniqueName(item, used);
                var bytes = await zip.AddFileAsync(name, item.Job!, token).ConfigureAwait(false);

                if (bytes < 0)
                {
                    item.Refusal = "The file was deleted before it reached the archive. Try it again.";
                    item.Job = null;

                    continue;
                }

                item.EntryName = name;
                item.DeliveredInAttempt = batch.Attempt;
            }

            await WriteManifestAsync(zip, batch, token).ConfigureAwait(false);

            return batch.Complete();
        }
        catch (OperationCanceledException) when (batch.IsCancelled)
        {
            // Cancel is a deletion trigger for every file the batch still holds (design 8.4).
            SettleAll(batch, cancelled: true);

            return BatchState.Cancelled;
        }
        catch (IOException)
        {
            // The reader went away: the batch keeps every item's place, and every file it held goes,
            // so a retry starts from the entry that never arrived rather than from a stale file.
            SettleAll(batch, cancelled: false);

            return batch.TrySetState(BatchState.Abandoned) ? BatchState.Abandoned : batch.State;
        }
        finally
        {
            batch.EndRun();
        }
    }

    /// <summary>
    /// Gets one item to <see cref="JobState.Ready"/>, parking and resuming around a pause. Returns
    /// false when the item cannot be delivered: refused by its source, failed, or expired.
    /// </summary>
    private async Task<bool> FetchAsync(BatchDownload batch, BatchItem item, CancellationToken ct)
    {
        while (true)
        {
            await batch.WaitWhilePausedAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            if (item.Job is { } existing)
            {
                if (existing.State is JobState.Ready)
                {
                    return true;
                }

                if (existing.State is JobState.Done)
                {
                    return true;
                }

                else if (existing.State is JobState.Paused && !_files.Exists(existing.TempPath))
                {
                    item.RestartedFromZero = true;
                    item.Job = null;
                }
                else if (JobStateMachine.IsTerminal(existing.State))
                {
                    // Expired at the ceiling, or abandoned when an earlier archive died. The row is
                    // kept for the audit, and the item gets a fresh job because the file it had is
                    // gone: a retried archive re-fetches what it never delivered.
                    item.RestartedFromZero |= existing.State is JobState.Expired;
                    item.Job = null;
                }
            }

            if (item.Job is null)
            {
                if (!await CreateJobAsync(batch, item, ct).ConfigureAwait(false))
                {
                    return false;
                }
            }

            await WaitForCapacityAsync(batch, item, ct).ConfigureAwait(false);

            var result = await _relay.RunToFileAsync(item.Job!, batch.PauseSignal, ct).ConfigureAwait(false);

            switch (result.Outcome)
            {
                case TransferOutcome.Complete:
                    return true;

                case TransferOutcome.Paused:
                    // Parked with its bytes: loop back, wait for the resume, and continue from them.
                    continue;

                default:
                    if (result.Fault is not null && item.Job is { } failed)
                    {
                        failed.LastFault = result.Fault;
                    }

                    return false;
            }
        }
    }

    private async Task<bool> CreateJobAsync(BatchDownload batch, BatchItem item, CancellationToken ct)
    {
        ResolvedMedia media;

        try
        {
            media = await _resolver.ResolveAsync(item.AdRef, ct).ConfigureAwait(false);
        }
        catch (MediaNotAvailableException refusal)
        {
            item.Refusal = refusal.Message;

            return false;
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // One item's source being throttled must not cost the other nineteen their files, so the
            // item fails with its sentence and the queue carries on.
            item.Failure = failure.Message;

            return false;
        }

        var job = _jobs.Create(
            batch.UserId,
            media.Url,
            media.ContentType,
            media.SupportsRange,
            _clock.GetUtcNow(),
            TimeSpan.FromMinutes(_options.MaxAgeMinutes),
            (id, token) => _files.CreatePath(id, token));

        item.Job = job;

        return true;
    }

    /// <summary>
    /// At the byte cap a download queues instead of starting (criterion 8). A batch waits here
    /// rather than failing the item, and it keeps checking the pause and cancel signals while it
    /// waits.
    /// </summary>
    private async Task WaitForCapacityAsync(BatchDownload batch, BatchItem item, CancellationToken ct)
    {
        while (!_budget.CanStart(batch.UserId))
        {
            if (item.Job is { } job && job.State is JobState.Queued)
            {
                _settlement.TryWaitForCapacity(job.Id);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), ct).ConfigureAwait(false);
            await batch.WaitWhilePausedAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Deletes every file the batch still holds. A cancel says Cancelled and an abandoned archive
    /// says Abandoned, so the audit distinguishes a user's decision from a dropped connection.
    /// </summary>
    private void SettleAll(BatchDownload batch, bool cancelled)
    {
        foreach (var item in batch.Items)
        {
            if (item.Job is not { } job || JobStateMachine.IsTerminal(job.State))
            {
                continue;
            }

            if (cancelled)
            {
                _settlement.TryCancel(job.Id);
            }
            else
            {
                _settlement.TryAbandon(job.Id, "the archive reader disconnected");
            }
        }
    }

    private static string UniqueName(BatchItem item, HashSet<string> used)
    {
        var collision = 1;

        while (true)
        {
            var name = BatchNaming.EntryName(
                item.Position,
                item.AdRef.Source,
                item.AdId,
                item.Advertiser,
                item.FirstShown,
                ".mp4",
                collision);

            if (used.Add(name))
            {
                return name;
            }

            collision++;
        }
    }

    private async Task WriteManifestAsync(ZipWriter zip, BatchDownload batch, CancellationToken ct)
    {
        var items = batch.Items;

        await zip.AddTextAsync(ManifestCsv, Csv(items, batch), ct).ConfigureAwait(false);
        await zip.AddTextAsync(ManifestJson, Json(items, batch), ct).ConfigureAwait(false);
    }

    private string Csv(IReadOnlyList<BatchItem> items, BatchDownload batch)
    {
        var builder = new StringBuilder();
        builder.AppendLine("position,filename,source,ad_id,advertiser,first_shown,bytes,state,delivered_attempt");

        foreach (var item in items)
        {
            builder.Append(item.Position.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(Quote(item.EntryName ?? string.Empty)).Append(',')
                .Append(item.AdRef.Source.ToString()).Append(',')
                .Append(Quote(item.AdId ?? string.Empty)).Append(',')
                .Append(Quote(item.Advertiser)).Append(',')
                .Append(item.FirstShown?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty).Append(',')
                .Append(item.Bytes.ToString(CultureInfo.InvariantCulture)).Append(',')
                .Append(StateOf(item)).Append(',')
                .Append(item.DeliveredInAttempt?.ToString(CultureInfo.InvariantCulture) ?? string.Empty)
                .AppendLine();
        }

        builder.AppendLine();
        builder.Append("# batch ").Append(batch.Id.ToString("D"))
            .Append(" attempt ").Append(batch.Attempt.ToString(CultureInfo.InvariantCulture))
            .AppendLine();

        return builder.ToString();
    }

    private static string Json(IReadOnlyList<BatchItem> items, BatchDownload batch)
    {
        var payload = new
        {
            batchId = batch.Id,
            name = batch.Name,
            attempt = batch.Attempt,
            createdAt = batch.CreatedAt,
            state = batch.State.ToString(),
            items = items.Select(item => new
            {
                position = item.Position,
                filename = item.EntryName,
                source = item.AdRef.Source.ToString(),
                surface = item.AdRef.Surface.ToString(),
                adId = item.AdId,
                advertiser = item.Advertiser,
                firstShown = item.FirstShown?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                bytes = item.Bytes,
                state = StateOf(item),
                deliveredAttempt = item.DeliveredInAttempt,
                note = item.Refusal ?? item.Failure,
                restartedFromZero = item.RestartedFromZero,
            }),
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }

    private static string StateOf(BatchItem item)
    {
        if (item.IsDelivered)
        {
            return JobState.Done.ToString();
        }

        if (item.Refusal is not null)
        {
            return "Refused";
        }

        return item.Failure is not null
            ? JobState.Failed.ToString()
            : item.Job?.State.ToString() ?? JobState.Queued.ToString();
    }

    private static string Quote(string value) =>
        value.Contains(',', StringComparison.Ordinal) || value.Contains('"', StringComparison.Ordinal)
            ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
            : value;
}
