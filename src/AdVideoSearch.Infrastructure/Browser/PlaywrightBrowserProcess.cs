using System.Diagnostics;
using System.Text.Json;
using Microsoft.Playwright;

namespace AdVideoSearch.Infrastructure.Browser;

/// <summary>
/// Launches the installed Chrome through Playwright. This is the only code in the solution that
/// speaks Playwright (design 3.1), and it is confined to the browser host process.
/// </summary>
public sealed class PlaywrightBrowserProcessFactory : IBrowserProcessFactory
{
    private readonly BrowserOptions _options;

    public PlaywrightBrowserProcessFactory(BrowserOptions options) =>
        _options = options ?? throw new ArgumentNullException(nameof(options));

    public async Task<IBrowserProcess> LaunchAsync(CancellationToken ct) =>
        await PlaywrightBrowserProcess.LaunchAsync(_options, ct).ConfigureAwait(false);
}

internal sealed class PlaywrightBrowserProcess : IBrowserProcess
{
    private readonly IPlaywright _playwright;
    private readonly IBrowser _browser;
    private readonly IBrowserContext _anchor;
    private readonly BrowserOptions _options;
    private int _searches;
    private int _closed;

    private PlaywrightBrowserProcess(
        IPlaywright playwright,
        IBrowser browser,
        IBrowserContext anchor,
        BrowserOptions options,
        string profileDirectory)
    {
        _playwright = playwright;
        _browser = browser;
        _anchor = anchor;
        _options = options;
        ProfileDirectory = profileDirectory;
        StartedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// The profile this process was launched with. Every Chrome process for it carries this path in
    /// its command line, which is how shutdown finds the whole tree.
    /// </summary>
    public string ProfileDirectory { get; }

    public DateTimeOffset StartedAt { get; }

    public int SearchesServed => Volatile.Read(ref _searches);

    public bool IsClosed => Volatile.Read(ref _closed) == 1 || !_browser.IsConnected;

    internal static async Task<PlaywrightBrowserProcess> LaunchAsync(BrowserOptions options, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var playwright = await Playwright.CreateAsync().ConfigureAwait(false);

        var token = string.IsNullOrWhiteSpace(options.ProfileToken)
            ? "p" + Guid.NewGuid().ToString("N")
            : options.ProfileToken;

        var profileDirectory = Path.Combine(Path.GetTempPath(), "advideosearch-browser-" + token);

        // A persistent context is the only way to give Chrome a profile directory of our own:
        // Playwright refuses --user-data-dir as a launch argument. Owning the profile is what makes
        // the whole process tree killable at shutdown, because every Chrome process for it carries
        // that path in its command line. The anchor context stays empty; sessions are extra contexts
        // on the same browser, so one Chrome process still serves two slots.
        var launch = new BrowserTypeLaunchPersistentContextOptions
        {
            Headless = options.Headless,
            Args =
            [
                "--disable-dev-shm-usage",
                "--disable-background-networking",
                "--disable-background-timer-throttling",
            ],
        };

        if (!string.IsNullOrWhiteSpace(options.ExecutablePath))
        {
            launch.ExecutablePath = options.ExecutablePath;
        }
        else
        {
            launch.Channel = options.Channel;
        }

        try
        {
            var anchor = await playwright.Chromium.LaunchPersistentContextAsync(profileDirectory, launch).ConfigureAwait(false);

            var browser = anchor.Browser
                ?? throw new BrowserFaultException(
                    BrowserFault.Upstream,
                    "The persistent browser context did not expose its browser, so no second session can be created.");

            return new PlaywrightBrowserProcess(playwright, browser, anchor, options, profileDirectory);
        }
        catch
        {
            playwright.Dispose();
            ChromeProcessGuard.Kill(profileDirectory, TimeSpan.FromSeconds(5));

            throw;
        }
    }

    /// <summary>
    /// One session: a browser context with its own cookies, and the resource blocking that keeps
    /// images, media and fonts off the wire (design 5.1, step 3).
    /// </summary>
    public async Task<IBrowserSession> CreateSessionAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (IsClosed)
        {
            throw new BrowserFaultException(BrowserFault.Upstream, "The browser process is no longer connected.");
        }

        var context = await _browser
            .NewContextAsync(new BrowserNewContextOptions
            {
                Locale = "en-US",
                ViewportSize = new ViewportSize { Width = 1280, Height = 900 },
            })
            .ConfigureAwait(false);

        var session = new PlaywrightBrowserSession(
            context,
            _options,
            Guid.NewGuid().ToString("N"),
            () => Interlocked.Increment(ref _searches));

        await context.RouteAsync("**/*", session.HandleRouteAsync).ConfigureAwait(false);

        return session;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
        {
            return;
        }

        try
        {
            await _browser.CloseAsync().ConfigureAwait(false);
        }
        finally
        {
            _playwright.Dispose();

            // Closing the browser is not the same as nothing running: Chrome's zygote, GPU process,
            // renderers and crashpad handler each outlive a closed driver often enough to matter.
            // The profile path is on every one of their command lines, so it is the handle that
            // kills the tree (design 5.2: a clean shutdown leaves nothing running).
            ChromeProcessGuard.Kill(ProfileDirectory, TimeSpan.FromSeconds(5));
            ChromeProcessGuard.RemoveProfile(ProfileDirectory);
        }
    }
}

internal sealed class PlaywrightBrowserSession : IBrowserSession, IAsyncDisposable
{
    /// <summary>
    /// The three request types the spike found unnecessary: blocking them kept every record and
    /// cut responses per search from 177 to between 25 and 57 (measured, design 5.1).
    /// </summary>
    private static readonly HashSet<string> Blocked = new(StringComparer.Ordinal) { "image", "media", "font" };

    private readonly IBrowserContext _context;
    private readonly BrowserOptions _options;
    private readonly Action _onSearch;
    private int _searches;
    private int _requestsIssued;
    private int _requestsAborted;
    private int _closed;

    internal PlaywrightBrowserSession(
        IBrowserContext context,
        BrowserOptions options,
        string sessionId,
        Action onSearch)
    {
        _context = context;
        _options = options;
        _onSearch = onSearch;
        SessionId = sessionId;
    }

    public static IReadOnlyList<string> BlockedResourceTypes { get; } = ["image", "media", "font"];

    public string SessionId { get; }

    public int SearchesUsed => Volatile.Read(ref _searches);

    public bool IsUsable => Volatile.Read(ref _closed) == 0;

    public async Task<BrowserDocument> FetchAsync(BrowserRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!IsUsable)
        {
            throw new BrowserFaultException(BrowserFault.ShutDown, "This browser session has been closed.");
        }

        var started = Stopwatch.GetTimestamp();
        var issuedBefore = Volatile.Read(ref _requestsIssued);
        var abortedBefore = Volatile.Read(ref _requestsAborted);

        var page = await _context.NewPageAsync().ConfigureAwait(false);

        try
        {
            var documentStatus = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

            page.Response += (_, response) =>
            {
                if (response.Request.IsNavigationRequest && response.Status == 200)
                {
                    documentStatus.TrySetResult(response.Status);
                }
            };

            IResponse? first;

            try
            {
                first = await page
                    .GotoAsync(
                        request.Url.AbsoluteUri,
                        new PageGotoOptions
                        {
                            WaitUntil = WaitUntilState.Load,
                            Timeout = (float)_options.NavigationTimeout.TotalMilliseconds,
                        })
                    .ConfigureAwait(false);
            }
            catch (PlaywrightException error) when (IsTimeout(error))
            {
                throw new BrowserFaultException(
                    BrowserFault.Timeout,
                    $"{request.Url.Host} did not finish loading inside {_options.NavigationTimeoutSeconds} seconds.",
                    error);
            }
            catch (PlaywrightException error) when (IsNavigationInterrupted(error))
            {
                // The challenge document reloaded itself while the first navigation was still
                // settling. That is the measured shape of the challenge, not a failure.
                first = null;
            }
            catch (PlaywrightException error)
            {
                throw new BrowserFaultException(
                    BrowserFault.Upstream,
                    $"The browser could not load {request.Url.Host}: {error.Message}",
                    error);
            }

            var status = first?.Status ?? 0;
            var challengeHandled = false;

            if (status != 200)
            {
                if (status is 0 or 403)
                {
                    challengeHandled = true;

                    var window = request.ChallengeTimeout ?? _options.ChallengeTimeout;
                    var settled = await Task
                        .WhenAny(documentStatus.Task, Task.Delay(window, ct))
                        .ConfigureAwait(false);

                    ct.ThrowIfCancellationRequested();

                    if (!ReferenceEquals(settled, documentStatus.Task))
                    {
                        throw new BrowserFaultException(
                            BrowserFault.Blocked,
                            $"The challenge on {request.Url.Host} did not clear inside {window.TotalSeconds:0} seconds.",
                            403);
                    }

                    status = await documentStatus.Task.ConfigureAwait(false);

                    await page.WaitForLoadStateAsync(LoadState.Load).ConfigureAwait(false);
                }
                else
                {
                    throw new BrowserFaultException(
                        BrowserFault.Upstream,
                        $"{request.Url.Host} answered HTTP {status} for the document.",
                        status);
                }
            }

            var html = await ReadContentAsync(page, ct).ConfigureAwait(false);

            if (request.DocumentMarker is { Length: > 0 } marker
                && !html.Contains(marker, StringComparison.Ordinal))
            {
                // The document answered 200 but does not carry what the caller asked for yet: the
                // page may still be finishing its own scripted work, or a second navigation may be
                // on its way. Wait for the marker inside the navigation ceiling, then read again,
                // and only then call it a wall.
                var literal = JsonSerializer.Serialize(marker);

                try
                {
                    await page
                        .WaitForFunctionAsync(
                            $"() => document.documentElement.outerHTML.indexOf({literal}) >= 0",
                            null,
                            new PageWaitForFunctionOptions
                            {
                                Timeout = (float)_options.NavigationTimeout.TotalMilliseconds,
                            })
                        .ConfigureAwait(false);
                }
                catch (PlaywrightException)
                {
                    // Fall through: the re-read below decides.
                }

                html = await ReadContentAsync(page, ct).ConfigureAwait(false);

                if (!html.Contains(marker, StringComparison.Ordinal))
                {
                    throw new BrowserFaultException(
                        BrowserFault.UnexpectedDocument,
                        $"{request.Url.Host} answered HTTP {status} with a document that does not contain '{marker}'.",
                        status);
                }
            }

            var finalUrl = Uri.TryCreate(page.Url, UriKind.Absolute, out var resolved) ? resolved : request.Url;

            return new BrowserDocument(
                request.Url,
                finalUrl,
                status,
                html,
                Volatile.Read(ref _requestsIssued) - issuedBefore,
                Volatile.Read(ref _requestsAborted) - abortedBefore,
                challengeHandled,
                Stopwatch.GetElapsedTime(started));
        }
        finally
        {
            Interlocked.Increment(ref _searches);
            _onSearch();

            try
            {
                await page.CloseAsync().ConfigureAwait(false);
            }
            catch (PlaywrightException)
            {
                // A page that is already gone needs no closing; the session stays usable.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
        {
            return;
        }

        await _context.CloseAsync().ConfigureAwait(false);
    }

    internal Task HandleRouteAsync(IRoute route)
    {
        ArgumentNullException.ThrowIfNull(route);

        Interlocked.Increment(ref _requestsIssued);

        if (Blocked.Contains(route.Request.ResourceType))
        {
            Interlocked.Increment(ref _requestsAborted);

            return route.AbortAsync();
        }

        return route.ContinueAsync();
    }

    /// <summary>
    /// Reads the document, tolerating the one race the challenge leaves behind: the page can still
    /// be settling when the 200 arrives, and asking for its content mid-navigation throws rather
    /// than waiting. A page that will not settle inside a few attempts is a real fault.
    /// </summary>
    private static async Task<string> ReadContentAsync(IPage page, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await page.ContentAsync().ConfigureAwait(false);
            }
            catch (PlaywrightException error) when (attempt < 10 && IsNavigating(error))
            {
                ct.ThrowIfCancellationRequested();

                try
                {
                    await page.WaitForLoadStateAsync(LoadState.Load).ConfigureAwait(false);
                }
                catch (PlaywrightException)
                {
                    // The next navigation may still be starting; the delay below gives it room.
                }

                await Task.Delay(100, ct).ConfigureAwait(false);
            }
        }
    }

    private static bool IsNavigating(PlaywrightException error) =>
        error.Message.Contains("navigating", StringComparison.OrdinalIgnoreCase)
        || error.Message.Contains("changing the content", StringComparison.OrdinalIgnoreCase);

    private static bool IsTimeout(PlaywrightException error) =>
        error.Message.Contains("Timeout", StringComparison.OrdinalIgnoreCase);

    private static bool IsNavigationInterrupted(PlaywrightException error) =>
        error.Message.Contains("interrupted", StringComparison.OrdinalIgnoreCase)
        || error.Message.Contains("ERR_ABORTED", StringComparison.OrdinalIgnoreCase);
}
