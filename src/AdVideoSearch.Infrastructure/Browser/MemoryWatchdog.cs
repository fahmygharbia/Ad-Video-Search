using System.Diagnostics;

namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// The third wall around Chrome (design 5.2): the host samples its own RSS every ten seconds, and
/// above the ceiling it stops taking work, finishes the search in flight and exits so a supervisor
/// restarts it. A crash-looping host is then visible as a source state rather than an outage.
/// </summary>
public sealed class MemoryWatchdog : IAsyncDisposable
{
    private readonly BrowserOptions _options;
    private readonly Func<long> _sample;
    private readonly TimeProvider _clock;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;
    private int _raised;
    private int _disposed;

    public MemoryWatchdog(BrowserOptions options, TimeProvider clock, Func<long>? sampler = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _sample = sampler ?? CurrentWorkingSet;
    }

    /// <summary>Raised once, with the sample that crossed the ceiling.</summary>
    public event EventHandler<long>? OverCeiling;

    public long LastSampleBytes { get; private set; }

    public bool HasRaised => Volatile.Read(ref _raised) == 1;

    /// <summary>Runs one sample. Returns true when the sample is over the ceiling.</summary>
    public bool Check()
    {
        var bytes = _sample();
        LastSampleBytes = bytes;

        if (bytes <= _options.MemoryCeilingBytes)
        {
            return false;
        }

        if (Interlocked.Exchange(ref _raised, 1) == 0)
        {
            OverCeiling?.Invoke(this, bytes);
        }

        return true;
    }

    public void Start()
    {
        _loop ??= Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.MemorySampleSeconds), _clock);

            try
            {
                while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
                {
                    if (Check())
                    {
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Shutdown, not a fault.
            }
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        await _stop.CancelAsync().ConfigureAwait(false);

        if (_loop is not null)
        {
            await _loop.ConfigureAwait(false);
        }

        _stop.Dispose();
    }

    private static long CurrentWorkingSet()
    {
        using var process = Process.GetCurrentProcess();

        return process.WorkingSet64;
    }
}
