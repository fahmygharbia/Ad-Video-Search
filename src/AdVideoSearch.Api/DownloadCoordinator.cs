using AdVideoSearch.Application.Search;
using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;
using AdVideoSearch.Application.Ports;

namespace AdVideoSearch.Api;

/// <summary>How a download request ended: started, or refused with the reason to show.</summary>
public sealed record DownloadStart(DownloadJob? Job, string? Refusal)
{
    public static DownloadStart Refused(string reason) => new(null, reason);

    public static DownloadStart Started(DownloadJob job) => new(job, null);
}

/// <summary>
/// The composition between the adapter contract and the relay: resolve the media at job start
/// (never at queue time), take a byte budget slot, then hand the transfer to the relay, which is
/// the only component that touches the disk.
/// </summary>
public sealed class DownloadCoordinator : IDisposable
{
    private readonly SourceRegistry _registry;
    private readonly DownloadJobStore _jobs;
    private readonly TempFileStore _files;
    private readonly MediaRelay _relay;
    private readonly DiskBudget _budget;
    private readonly TempFileSweeper _sweeper;
    private readonly JobSettlement _settlement;
    private readonly TimeProvider _clock;
    private readonly RelayOptions _options;
    private readonly Dictionary<Guid, CancellationTokenSource> _running = [];

    public DownloadCoordinator(
        SourceRegistry registry,
        DownloadJobStore jobs,
        TempFileStore files,
        MediaRelay relay,
        DiskBudget budget,
        TempFileSweeper sweeper,
        JobSettlement settlement,
        TimeProvider clock,
        RelayOptions options)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _relay = relay ?? throw new ArgumentNullException(nameof(relay));
        _budget = budget ?? throw new ArgumentNullException(nameof(budget));
        _sweeper = sweeper ?? throw new ArgumentNullException(nameof(sweeper));
        _settlement = settlement ?? throw new ArgumentNullException(nameof(settlement));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>
    /// Starts one download. A source that cannot hand over a file says so in a sentence rather
    /// than failing silently (design 4.4, NotSupported).
    /// </summary>
    public async Task<DownloadStart> StartAsync(
        string user,
        SourceId source,
        string internalKey,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        ArgumentException.ThrowIfNullOrWhiteSpace(internalKey);

        IAdSourceAdapter adapter;
        try
        {
            adapter = _registry.All.Single(candidate => candidate.Source == source);
        }
        catch (InvalidOperationException)
        {
            return DownloadStart.Refused($"{source} is not connected.");
        }

        MediaDescriptor descriptor;
        try
        {
            descriptor = await adapter
                .ResolveMediaAsync(new AdRef(source, adapter.Surface, internalKey), ct)
                .ConfigureAwait(false);
        }
        catch (AdapterFaultException fault)
        {
            return DownloadStart.Refused(fault.Message);
        }

        var path = (Guid id, string token) => _files.CreatePath(id, token);

        var job = _jobs.Create(
            user,
            descriptor.Url,
            descriptor.ContentType,
            descriptor.SupportsRange,
            _clock.GetUtcNow(),
            TimeSpan.FromMinutes(_options.MaxAgeMinutes),
            path);

        if (!_budget.CanStart(user))
        {
            _settlement.TryWaitForCapacity(job.Id);

            return DownloadStart.Started(job);
        }

        // The transfer starts when the caller asks for the bytes (design 8.3): the client's own
        // read is what the relay writes to, so its progress is the transfer's byte count and the
        // temporary file is never left behind unread.
        return DownloadStart.Started(job);
    }

    /// <summary>
    /// Runs one prepared job with the caller's stream attached. The caller's token is linked to the
    /// job's own cancellation, so the cancel route still stops the transfer and deletes the file.
    /// </summary>
    public async Task<long> StreamAsync(DownloadJob job, Stream client, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(client);

        CancellationTokenSource cancellation;
        lock (_running)
        {
            if (_running.ContainsKey(job.Id))
            {
                throw new InvalidOperationException($"Job {job.Id:D} is already streaming.");
            }

            cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _running[job.Id] = cancellation;
        }

        try
        {
            return await _relay.RunToClientAsync(job, client, cancellation.Token).ConfigureAwait(false);
        }
        finally
        {
            lock (_running)
            {
                _running.Remove(job.Id);
            }

            cancellation.Dispose();
        }
    }

    /// <summary>Cancel is a deletion trigger, not a pause (design 8.4).</summary>
    public bool Cancel(Guid jobId, string user)
    {
        var job = _jobs.Find(jobId);

        if (job is null || !string.Equals(job.UserId, user, StringComparison.Ordinal))
        {
            return false;
        }

        // The state change and the deletion are one step: the cancel wins the job's final
        // transition and deletes its file, and the transfer that was running is refused.
        _settlement.TryCancel(jobId);

        lock (_running)
        {
            if (_running.TryGetValue(jobId, out var cancellation))
            {
                cancellation.Cancel();
            }
        }

        return true;
    }

    /// <summary>Every new search triggers the orphan sweep, so a stale file cannot accumulate.</summary>
    public void OnSearchStarted() => _sweeper.SweepAbandoned();

    public void Dispose()
    {
        lock (_running)
        {
            foreach (var cancellation in _running.Values)
            {
                cancellation.Cancel();
                cancellation.Dispose();
            }

            _running.Clear();
        }
    }
}
