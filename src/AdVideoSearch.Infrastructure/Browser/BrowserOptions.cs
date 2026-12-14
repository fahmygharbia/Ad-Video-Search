namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// The browser walls from design 5.2, as configuration (Appendix B): session recycling, process
/// recycling, the memory ceiling and the challenge window. Every number here was chosen in the
/// design and is marked as such; none of them was measured, which is why they are settings.
/// </summary>
public sealed class BrowserOptions
{
    public const string SectionName = "Browser";

    /// <summary>
    /// The installed Chrome channel. The design's spike ran a plain headless Chrome from this
    /// host, so the host drives that same binary instead of downloading a bundled Chromium.
    /// </summary>
    public string Channel { get; set; } = "chrome";

    /// <summary>An explicit Chrome binary, used instead of <see cref="Channel"/> when set.</summary>
    public string? ExecutablePath { get; set; }

    public bool Headless { get; set; } = true;

    /// <summary>Two browser slots in v1 (design 14, decision 4).</summary>
    public int PoolSize { get; set; } = 2;

    /// <summary>Searches before a session is retired (design 5.2).</summary>
    public int SessionMaxSearches { get; set; } = 20;

    /// <summary>Age before a session is retired (design 5.2).</summary>
    public int SessionMaxAgeMinutes { get; set; } = 10;

    /// <summary>Searches before the whole browser process is retired (design 5.2).</summary>
    public int ProcessMaxSearches { get; set; } = 100;

    /// <summary>Age before the whole browser process is retired (design 5.2).</summary>
    public int ProcessMaxAgeMinutes { get; set; } = 90;

    /// <summary>The watchdog ceiling for one browser process: 1.5 GB (design 5.2).</summary>
    public long MemoryCeilingBytes { get; set; } = 1_610_612_736;

    /// <summary>How often the watchdog samples RSS (design 5.2).</summary>
    public int MemorySampleSeconds { get; set; } = 10;

    /// <summary>Wait for the document to come back 200 after the challenge (design 5.1, step 4).</summary>
    public int ChallengeTimeoutSeconds { get; set; } = 8;

    /// <summary>How long a search waits for a free session before it is told the pool is busy (design 5.1, step 1).</summary>
    public int LeaseTimeoutSeconds { get; set; } = 15;

    /// <summary>
    /// The navigation ceiling. Kept under the pipeline's 20-second per-source deadline so a stuck
    /// page is a browser fault with a reason rather than a cancelled search.
    /// </summary>
    public int NavigationTimeoutSeconds { get; set; } = 15;

    /// <summary>
    /// How long a leased session may sit unused before the host takes it back, so a client that
    /// died cannot hold a slot forever.
    /// </summary>
    public int IdleSessionMinutes { get; set; } = 2;

    /// <summary>
    /// The token that names this host's Chrome profile directory. Every Chrome process for the
    /// host carries it in its command line, which is what lets shutdown find and kill the whole
    /// tree (see <see cref="ChromeProcessGuard"/>). Left empty, each browser process gets a fresh
    /// one; a test sets it to watch one host's processes.
    /// </summary>
    public string ProfileToken { get; set; } = string.Empty;

    public TimeSpan SessionMaxAge => TimeSpan.FromMinutes(SessionMaxAgeMinutes);

    public TimeSpan ProcessMaxAge => TimeSpan.FromMinutes(ProcessMaxAgeMinutes);

    public TimeSpan ChallengeTimeout => TimeSpan.FromSeconds(ChallengeTimeoutSeconds);

    public TimeSpan LeaseTimeout => TimeSpan.FromSeconds(LeaseTimeoutSeconds);

    public TimeSpan NavigationTimeout => TimeSpan.FromSeconds(NavigationTimeoutSeconds);

    public TimeSpan IdleSession => TimeSpan.FromMinutes(IdleSessionMinutes);

    /// <summary>
    /// Fails at startup, naming the key, rather than at the first search (design 12.2).
    /// </summary>
    public void Validate()
    {
        Require(PoolSize >= 1 && PoolSize <= 8, nameof(PoolSize), "must be between 1 and 8");
        Require(SessionMaxSearches >= 1, nameof(SessionMaxSearches), "must be at least 1");
        Require(SessionMaxAgeMinutes >= 1, nameof(SessionMaxAgeMinutes), "must be at least 1");
        Require(ProcessMaxSearches >= SessionMaxSearches, nameof(ProcessMaxSearches), "must be at least SessionMaxSearches");
        Require(ProcessMaxAgeMinutes >= SessionMaxAgeMinutes, nameof(ProcessMaxAgeMinutes), "must be at least SessionMaxAgeMinutes");
        Require(MemoryCeilingBytes >= 268_435_456, nameof(MemoryCeilingBytes), "must be at least 256 MB");
        Require(MemorySampleSeconds >= 1, nameof(MemorySampleSeconds), "must be at least 1 second");
        Require(ChallengeTimeoutSeconds >= 1, nameof(ChallengeTimeoutSeconds), "must be at least 1 second");
        Require(LeaseTimeoutSeconds >= 1, nameof(LeaseTimeoutSeconds), "must be at least 1 second");
        Require(NavigationTimeoutSeconds >= 1, nameof(NavigationTimeoutSeconds), "must be at least 1 second");
        Require(IdleSessionMinutes >= 1, nameof(IdleSessionMinutes), "must be at least 1 minute");
        Require(!string.IsNullOrWhiteSpace(Channel) || !string.IsNullOrWhiteSpace(ExecutablePath), nameof(Channel), "a channel or an executable path is required");
    }

    private static void Require(bool condition, string key, string requirement)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"{SectionName}:{key} {requirement}.");
        }
    }
}
