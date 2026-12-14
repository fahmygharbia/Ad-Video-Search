namespace AdVideoSearch.Infrastructure.Relay;

/// <summary>
/// The byte caps that keep the temporary volume bounded (design 8.4, criterion 8): at the cap a
/// new download waits for capacity instead of starting, and usage never passes the global cap.
/// </summary>
public sealed class DiskBudget
{
    private readonly DownloadJobStore _jobs;
    private readonly RelayOptions _options;

    public DiskBudget(DownloadJobStore jobs, RelayOptions options)
    {
        _jobs = jobs ?? throw new ArgumentNullException(nameof(jobs));
        _options = options ?? throw new ArgumentNullException(nameof(options));
    }

    public bool CanStart(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        return _jobs.BytesFor(userId) < _options.PerUserMaxBytes
            && _jobs.TotalBytes() < _options.GlobalMaxBytes;
    }

    /// <summary>The share of the global cap in use, which the 70% alert reads.</summary>
    public double Utilisation => (double)_jobs.TotalBytes() / _options.GlobalMaxBytes;
}
