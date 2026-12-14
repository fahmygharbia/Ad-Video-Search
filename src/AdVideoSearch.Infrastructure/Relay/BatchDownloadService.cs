using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>What a batch request produced: the batch, or the sentence explaining the refusal.</summary>
public sealed record BatchCreateResult(BatchDownload? Batch, string? Refusal)
{
    public static BatchCreateResult Refused(string sentence) => new(null, sentence);
}

/// <summary>
/// The batch list: creation with the per-batch cap, the owner check every route goes through, and
/// the lookup the pause, resume, cancel and archive routes share.
/// </summary>
public sealed class BatchDownloadService
{
    private readonly Dictionary<Guid, BatchDownload> _batches = [];
    private readonly Lock _gate = new();
    private readonly TimeProvider _clock;
    private readonly RelayOptions _options;

    public BatchDownloadService(TimeProvider clock, RelayOptions options)
    {
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    /// <summary>The cap, so the API can say the number in the sentence it refuses with.</summary>
    public int MaxItems => _options.MaxBatchItems;

    /// <summary>
    /// The sentence a batch request is refused with, or null when it may proceed. The API asks this
    /// before it reserves any allowance, so a batch that is too big is refused for being too big
    /// rather than for being over quota.
    /// </summary>
    public string? Validate(IReadOnlyList<BatchItemSpec> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items.Count == 0)
        {
            return "A batch needs at least one ad.";
        }

        return items.Count > _options.MaxBatchItems
            ? $"A batch holds up to {_options.MaxBatchItems} ads. Select fewer and download them in two batches."
            : null;
    }

    /// <summary>
    /// Creates a batch in the order the items were given. The cap is a refusal, not a truncation:
    /// an archive that quietly lost its last five ads would look complete.
    /// </summary>
    public BatchCreateResult Create(string userId, string name, IReadOnlyList<BatchItemSpec> items)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentNullException.ThrowIfNull(items);

        if (Validate(items) is { } refusal)
        {
            return BatchCreateResult.Refused(refusal);
        }

        var batch = new BatchDownload(Guid.NewGuid(), userId, name, _clock.GetUtcNow());

        foreach (var item in items)
        {
            batch.Add(item);
        }

        lock (_gate)
        {
            _batches.Add(batch.Id, batch);
        }

        return new BatchCreateResult(batch, null);
    }

    /// <summary>The batch when the caller owns it, otherwise null, which the routes answer with 404.</summary>
    public BatchDownload? Find(Guid id, string? userId)
    {
        lock (_gate)
        {
            return _batches.TryGetValue(id, out var batch)
                && string.Equals(batch.UserId, userId, StringComparison.Ordinal)
                    ? batch
                    : null;
        }
    }

    public IReadOnlyList<BatchDownload> All()
    {
        lock (_gate)
        {
            return _batches.Values.ToArray();
        }
    }
}
