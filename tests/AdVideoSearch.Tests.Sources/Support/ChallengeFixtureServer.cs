using System.Net;
using System.Net.Sockets;
using System.Text;

namespace AdVideoSearch.Tests.Sources.Support;

/// <summary>
/// The local challenge server from design 11.2: the first document request answers 403 with a
/// small JavaScript challenge shaped like the measured one, the script posts back, and the reload
/// is answered with the document. It also serves an image and a font so the resource blocking is
/// exercised, and it counts every request so a test can assert that a second search made no
/// challenge request.
/// </summary>
internal sealed class ChallengeFixtureServer : IDisposable
{
    public const string ChallengePath = "/__rd_verify_test";
    public const string CookieName = "rd_verify";

    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private readonly Lock _gate = new();
    private bool _disposed;

    public ChallengeFixtureServer(string documentHtml)
    {
        ArgumentNullException.ThrowIfNull(documentHtml);

        DocumentHtml = documentHtml;

        var port = FreePort();
        BaseAddress = new Uri($"http://127.0.0.1:{port}/");

        _listener.Prefixes.Add(BaseAddress.ToString());
        _listener.Start();
        _loop = Task.Run(() => AcceptAsync(_stop.Token));
    }

    public Uri BaseAddress { get; }

    public string DocumentHtml { get; set; }

    public int ChallengeResponses { get; private set; }

    public int DocumentResponses { get; private set; }

    public int VerifyPosts { get; private set; }

    public int ImageRequests { get; private set; }

    public int FontRequests { get; private set; }

    /// <summary>The library URL a search would use, pointed at this server.</summary>
    public Uri LibraryUrl(string query = "q=nike&country=EG") => new(BaseAddress, "ads/library/?" + query);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        _stop.Cancel();
        _listener.Stop();
        _listener.Close();

        try
        {
            _loop.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // The accept loop ends when the listener closes.
        }

        _stop.Dispose();
    }

    private async Task AcceptAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext context;

            try
            {
                context = await _listener.GetContextAsync().WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (HttpListenerException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            Handle(context);
        }
    }

    private void Handle(HttpListenerContext context)
    {
        var path = context.Request.Url?.AbsolutePath ?? string.Empty;

        lock (_gate)
        {
            switch (path)
            {
                case "/ads/library/" or "/ads/library":
                    var verified = context.Request.Cookies[CookieName]?.Value == "ok";

                    if (verified)
                    {
                        DocumentResponses++;
                        Answer(context, 200, "text/html; charset=utf-8", DocumentHtml);
                    }
                    else
                    {
                        ChallengeResponses++;
                        Answer(context, 403, "text/html; charset=utf-8", ChallengeBody());
                    }

                    return;

                case ChallengePath:
                    VerifyPosts++;
                    context.Response.AppendHeader("Set-Cookie", $"{CookieName}=ok; Path=/; HttpOnly");
                    Answer(context, 204, "text/plain", string.Empty);
                    return;

                case "/media/blocked.jpg":
                    ImageRequests++;
                    Answer(context, 200, "image/jpeg", new string('x', 256));
                    return;

                case "/fonts/blocked.woff2":
                    FontRequests++;
                    Answer(context, 200, "font/woff2", new string('f', 128));
                    return;

                default:
                    Answer(context, 404, "text/plain", "not found");
                    return;
            }
        }
    }

    /// <summary>The measured shape: a script that posts a verification and then reloads the page.</summary>
    private static string ChallengeBody() =>
        $$"""
        <!DOCTYPE html>
        <html>
        <head><title>Ad Library</title></head>
        <body>
        <script>
        (function() {
          function executeChallenge() {
            fetch('{{ChallengePath}}?challenge=3', { method: 'POST' }).finally(() => window.location.reload());
          }
          if (document.readyState !== 'loading') { executeChallenge(); }
          else { document.addEventListener('DOMContentLoaded', executeChallenge); }
        })();
        </script>
        </body>
        </html>
        """;

    private static void Answer(HttpListenerContext context, int status, string contentType, string body)
    {
        var bytes = Encoding.UTF8.GetBytes(body);

        context.Response.StatusCode = status;
        context.Response.ContentType = contentType;
        context.Response.ContentLength64 = bytes.Length;
        context.Response.OutputStream.Write(bytes, 0, bytes.Length);
        context.Response.OutputStream.Close();
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        return port;
    }
}
