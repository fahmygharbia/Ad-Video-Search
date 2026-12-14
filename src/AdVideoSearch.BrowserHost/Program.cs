using System.Net;
using AdVideoSearch.Infrastructure.Browser;

var builder = WebApplication.CreateBuilder(args);

var options = new BrowserOptions();
builder.Configuration.GetSection(BrowserOptions.SectionName).Bind(options);
options.Validate();

// Loopback only: the host is a local worker for the API on the same machine, not a service
// anything else can reach (design 3.1).
var port = builder.Configuration.GetValue("Host:Port", 5199);

builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, port));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(options);
builder.Services.AddSingleton<IBrowserProcessFactory, PlaywrightBrowserProcessFactory>();
builder.Services.AddSingleton<BrowserPool>();
builder.Services.AddSingleton<IBrowserSessionPool>(services => services.GetRequiredService<BrowserPool>());
builder.Services.AddSingleton<BrowserSessionRegistry>();
builder.Services.AddSingleton(services => new MemoryWatchdog(options, services.GetRequiredService<TimeProvider>()));
builder.Services.AddHostedService<BrowserHostLifetime>();

var app = builder.Build();

app.MapGet("/health", (BrowserPool pool) => Results.Ok(new { status = "ok", pool = pool.Snapshot() }));

app.MapGet("/pool", (BrowserPool pool) => Results.Ok(pool.Snapshot()));

// Leasing a session is where a search queues when both slots are busy (design 5.1, step 1).
app.MapPost(
    "/sessions",
    async (IBrowserSessionPool pool, BrowserSessionRegistry registry, CancellationToken ct) =>
    {
        try
        {
            var lease = await pool.AcquireAsync(ct).ConfigureAwait(false);
            var id = registry.Add(lease);

            return Results.Ok(new SessionLeaseDto(id, lease.Session.SearchesUsed));
        }
        catch (BrowserFaultException fault)
        {
            return Fault(fault);
        }
    });

// The document for one URL, through one leased session (design 3.1).
app.MapPost(
    "/sessions/{sessionId}/fetch",
    async (string sessionId, FetchRequestDto request, BrowserSessionRegistry registry, CancellationToken ct) =>
    {
        var session = registry.Find(sessionId);

        if (session is null)
        {
            return Results.NotFound(new BrowserFaultDto(BrowserFault.ShutDown.ToString(), $"Session '{sessionId}' is not leased.", null));
        }

        if (request.Url is null || !Uri.TryCreate(request.Url, UriKind.Absolute, out var url))
        {
            return Results.BadRequest(new BrowserFaultDto(BrowserFault.Upstream.ToString(), "A fetch needs an absolute URL.", null));
        }

        var document = new BrowserRequest(
            url,
            request.DocumentMarker,
            request.ChallengeTimeoutSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : null);

        try
        {
            var fetched = await session.FetchAsync(document, ct).ConfigureAwait(false);

            return Results.Ok(new FetchResponseDto(
                fetched.StatusCode,
                fetched.Html,
                fetched.FinalUrl?.AbsoluteUri,
                fetched.RequestsIssued,
                fetched.RequestsAborted,
                fetched.ChallengeHandled,
                fetched.Elapsed.TotalMilliseconds));
        }
        catch (BrowserFaultException fault)
        {
            return Fault(fault);
        }
    });

app.MapDelete(
    "/sessions/{sessionId}",
    async (string sessionId, BrowserSessionRegistry registry) =>
        await registry.ReleaseAsync(sessionId).ConfigureAwait(false) ? Results.NoContent() : Results.NotFound());

app.Run();

static IResult Fault(BrowserFaultException fault) =>
    Results.Json(
        new BrowserFaultDto(fault.Fault.ToString(), fault.Message, fault.StatusCode),
        statusCode: fault.Fault is BrowserFault.Busy ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status502BadGateway);

/// <summary>Exposed so the tests can host the browser host in process.</summary>
public partial class Program
{
}
