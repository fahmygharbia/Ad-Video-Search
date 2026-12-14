using System.Net;
using System.Net.Sockets;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// A media host on loopback that serves a body of known size, and can hold every response until
/// the test releases it. Holding is what makes two downloads provably in flight at the same time,
/// which is the only way to test the in-flight cap honestly.
/// </summary>
public sealed class TestMediaHost : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly int _bytes;
    private readonly bool _gated;
    private int _requests;

    public TestMediaHost(int bytes = 65_536, bool gated = false)
    {
        _bytes = bytes;
        _gated = gated;

        var port = FreePort();
        Url = new Uri($"http://127.0.0.1:{port}/media.mp4");
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Start();

        _ = Task.Run(AcceptAsync);
    }

    public Uri Url { get; }

    /// <summary>One release lets one held response finish.</summary>
    public SemaphoreSlim Release { get; } = new(0, 64);

    public int Requests => Volatile.Read(ref _requests);

    /// <summary>Waits until this many requests have arrived, so a test can be sure they overlap.</summary>
    public async Task WaitForRequestsAsync(int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);

        while (Requests < count)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException($"Only {Requests} of {count} media requests arrived.");
            }

            await Task.Delay(20);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Close();
        _stop.Dispose();
        Release.Dispose();
    }

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;

            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                return;
            }

            _ = Task.Run(() => ServeAsync(context), CancellationToken.None);
        }
    }

    private async Task ServeAsync(HttpListenerContext context)
    {
        Interlocked.Increment(ref _requests);

        try
        {
            context.Response.ContentType = "video/mp4";
            context.Response.ContentLength64 = _bytes;

            if (_gated)
            {
                await Release.WaitAsync(_stop.Token).ConfigureAwait(false);
            }

            var chunk = new byte[8_192];
            var written = 0;

            while (written < _bytes)
            {
                var size = Math.Min(chunk.Length, _bytes - written);

                await context.Response.OutputStream.WriteAsync(chunk.AsMemory(0, size), _stop.Token).ConfigureAwait(false);
                written += size;
            }

            context.Response.Close();
        }
        catch (Exception)
        {
            try
            {
                context.Response.Abort();
            }
            catch (ObjectDisposedException)
            {
                // The listener is already gone; nothing left to abort.
            }
        }
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        return port;
    }
}
