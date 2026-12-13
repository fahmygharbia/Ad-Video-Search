using System.Text.Json.Serialization;
using AdSearch.Api;
using AdSearch.Api.Accounts;
using AdSearch.Application.Accounts;
using AdSearch.Application.Search;
using AdSearch.Domain;
using AdSearch.Infrastructure;
using AdSearch.Infrastructure.Accounts;
using AdSearch.Relay;
using AdSearch.Sources.Abstractions;
using AdSearch.Browser;
using AdSearch.Sources.Google;
using AdSearch.Sources.Meta;
using AdSearch.Sources.TikTok;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOptions<RelayOptions>()
    .BindConfiguration(RelayOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services
    .AddOptions<SearchOptions>()
    .BindConfiguration(SearchOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services
    .AddOptions<TikTokOptions>()
    .BindConfiguration(TikTokOptions.SectionName)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);

// The Meta source reaches its browser through the browser host, which is its own process
// (design 3.1). The section is read here so a bad address fails the deploy, not the first search.
var metaSource = builder.Configuration.GetSection(MetaSourceOptions.SectionName).Get<MetaSourceOptions>()
    ?? new MetaSourceOptions();

metaSource.Validate();
builder.Services.AddSingleton(metaSource);

// The TikTok salt is configuration, not a constant: it rotates on any deploy, so a rotation is an
// appsettings or environment change and the adapter is unchanged.
var tiktokSource = builder.Configuration.GetSection(TikTokOptions.SectionName).Get<TikTokOptions>()
    ?? new TikTokOptions();

tiktokSource.Validate();
builder.Services.AddSingleton(tiktokSource);

// The account surface (M6): the documents in force, the administrators, the session lifetime and
// the pepper behind the address hash. A bad section fails the deploy here, not the first sign-up.
var accountOptions = builder.Configuration.GetSection(AccountOptions.SectionName).Get<AccountOptions>()
    ?? new AccountOptions();

accountOptions.Validate(builder.Environment);
builder.Services.AddSingleton(accountOptions);
builder.Services.AddSingleton(accountOptions.ToSettings());
builder.Services.AddSingleton(new TermsPolicy(accountOptions.ToDocuments()));
builder.Services.AddSingleton(new IpHasher(accountOptions));

// One limiter for the process: the in-flight slots are the requests it is holding.
builder.Services.AddSingleton<ConcurrencyLimiter>();
builder.Services.AddScoped<CallerAccessor>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<QuotaService>(services =>
{
    var search = services.GetRequiredService<IOptions<SearchOptions>>().Value;

    return new QuotaService(
        search.Quota,
        services.GetRequiredService<IUsageLedger>(),
        services.GetRequiredService<ConcurrencyLimiter>(),
        services.GetRequiredService<TimeProvider>());
});

// Accounts, terms and usage counters live in Postgres. The connection string is configuration and
// a secret: it comes from the environment in every deployment, never from the repository.
var accountsConnection = builder.Configuration.GetConnectionString(AccountsConfiguration.ConnectionStringName);

if (string.IsNullOrWhiteSpace(accountsConnection))
{
    throw new InvalidOperationException(
        $"ConnectionStrings:{AccountsConfiguration.ConnectionStringName} must be set. Supply it from the environment.");
}

builder.Services.AddAccountsInfrastructure(accountsConnection);

// Enums travel as names on the wire, so a browser can post "Google" and read "PreviewOnly".
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// The relay's options are consumed directly by the types that hold them, so one instance is
// registered alongside the validated options object.
builder.Services.AddSingleton(services => services.GetRequiredService<IOptions<RelayOptions>>().Value);
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks().AddCheck<TempRootReadinessCheck>("temp-root", tags: ["ready"]);

// The session cookie. HttpOnly, strict same-site and secure outside development; the account is
// re-read on every request so a suspension takes effect on the next one rather than at the next
// cookie lifetime.
builder.Services
    .AddAuthentication(SessionCookie.Scheme)
    .AddCookie(SessionCookie.Scheme, options =>
    {
        options.Cookie.Name = SessionCookie.Name;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Strict;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.ExpireTimeSpan = TimeSpan.FromDays(accountOptions.CookieDays);
        options.SlidingExpiration = true;
        options.Events.OnValidatePrincipal = async context =>
        {
            var callers = context.HttpContext.RequestServices.GetRequiredService<CallerAccessor>();
            var account = context.Principal is null
                ? null
                : await callers.ResolveAsync(context.Principal, context.HttpContext.RequestAborted).ConfigureAwait(false);

            if (account is null)
            {
                // The account behind this cookie is gone. The cookie goes with it.
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(SessionCookie.Scheme).ConfigureAwait(false);

                return;
            }

            callers.Remember(context.HttpContext, account);
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy(AccountPolicies.Account, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new ActiveAccountRequirement()));

    options.AddPolicy(AccountPolicies.Member, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new ActiveAccountRequirement(), new TermsAcceptedRequirement()));

    options.AddPolicy(AccountPolicies.Administrator, policy => policy
        .RequireAuthenticatedUser()
        .RequireRole(AccountRoles.Administrator)
        .AddRequirements(new ActiveAccountRequirement()));
});

builder.Services.AddScoped<IAuthorizationHandler, ActiveAccountHandler>();
builder.Services.AddScoped<IAuthorizationHandler, TermsAcceptedHandler>();
builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, AccountAuthorizationResultHandler>();

// The fetcher is built from the declared capabilities, so the rate policy exists before the
// adapter that needs the fetcher does.
builder.Services.AddSingleton<IUpstreamFetcher>(services =>
{
    var search = services.GetRequiredService<IOptions<SearchOptions>>().Value;
    var policy = new UpstreamPolicy(
        [GoogleAdapter.DeclaredCapabilities, MetaAdapter.DeclaredCapabilities, TikTokAdapter.DeclaredCapabilities],
        search.PerSourceTimeout);

    return new HttpUpstreamFetcher(new HttpClient { Timeout = Timeout.InfiniteTimeSpan }, services.GetRequiredService<TimeProvider>(), policy);
});

builder.Services.AddSingleton<GoogleAdapter>();
builder.Services.AddSingleton<IAdSourceAdapter>(services => services.GetRequiredService<GoogleAdapter>());

if (metaSource.Enabled)
{
    // The pool lives in the browser host process; this is the client that leases a session from it.
    builder.Services.AddSingleton<IBrowserSessionPool>(_ => new BrowserHostPool(
        new HttpClient
        {
            BaseAddress = new Uri(metaSource.BrowserHostBaseAddress, UriKind.Absolute),
            Timeout = metaSource.RequestTimeout,
        }));

    builder.Services.AddSingleton(services => new MetaMediaIndex(services.GetRequiredService<TimeProvider>()));
    builder.Services.AddSingleton(services => new MetaAdapter(
        services.GetRequiredService<IBrowserSessionPool>(),
        services.GetRequiredService<MetaMediaIndex>()));
    builder.Services.AddSingleton<IAdSourceAdapter>(services => services.GetRequiredService<MetaAdapter>());
}
builder.Services.AddSingleton<TikTokMediaIndex>();
builder.Services.AddSingleton(services => new TikTokSaltProvider(
    services.GetRequiredService<IUpstreamFetcher>(),
    services.GetRequiredService<TikTokOptions>(),
    services.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(services => new TikTokSignatureProvider(
    services.GetRequiredService<TikTokSaltProvider>(),
    services.GetRequiredService<TikTokOptions>(),
    services.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(services => new TikTokAdapter(
    services.GetRequiredService<IUpstreamFetcher>(),
    services.GetRequiredService<TikTokSignatureProvider>(),
    services.GetRequiredService<TikTokMediaIndex>()));
builder.Services.AddSingleton<IAdSourceAdapter>(services => services.GetRequiredService<TikTokAdapter>());
builder.Services.AddSingleton(services => new SourceRegistry(services.GetServices<IAdSourceAdapter>()));
builder.Services.AddSingleton<ISearchCache, InMemorySearchCache>();
builder.Services.AddSingleton(services =>
{
    var search = services.GetRequiredService<IOptions<SearchOptions>>().Value;

    return new CacheCoordinator(
        services.GetRequiredService<ISearchCache>(),
        services.GetRequiredService<TimeProvider>(),
        search.CacheTtl);
});
builder.Services.AddSingleton(services =>
{
    var search = services.GetRequiredService<IOptions<SearchOptions>>().Value;

    return new SearchOrchestrator(
        services.GetRequiredService<SourceRegistry>(),
        services.GetRequiredService<CacheCoordinator>(),
        services.GetRequiredService<TimeProvider>(),
        search.PerSourceTimeout);
});

builder.Services.AddSingleton<ThumbnailProxy>();
builder.Services.AddSingleton(services => new TempFileStore(
    services.GetRequiredService<IOptions<RelayOptions>>().Value.TempRoot));
builder.Services.AddSingleton(services => new DownloadJobStore(services.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<IDeletionAudit, DeletionAudit>();
builder.Services.AddSingleton<JobSettlement>();
builder.Services.AddSingleton(services => new MediaRelay(
    services.GetRequiredService<TempFileStore>(),
    services.GetRequiredService<DownloadJobStore>(),
    services.GetRequiredService<JobSettlement>(),
    new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }, disposeHandler: true),
    services.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton(services => new TempFileSweeper(
    services.GetRequiredService<TempFileStore>(),
    services.GetRequiredService<DownloadJobStore>(),
    services.GetRequiredService<JobSettlement>(),
    services.GetRequiredService<TimeProvider>(),
    services.GetRequiredService<IOptions<RelayOptions>>().Value));
builder.Services.AddSingleton(services => new DiskBudget(
    services.GetRequiredService<DownloadJobStore>(),
    services.GetRequiredService<IOptions<RelayOptions>>().Value));
builder.Services.AddSingleton<DownloadCoordinator>();
builder.Services.AddHostedService<TempFileSweeperService>();

// M5: the batch path. The relay's queue knows nothing about adapters, so the resolver is the one
// line that connects the two, and the runner is the only thing that walks a queue.
builder.Services.AddSingleton<ZipStreamer>();
builder.Services.AddSingleton<IMediaResolver, AdapterMediaResolver>();
builder.Services.AddSingleton<BatchDownloadService>();
builder.Services.AddSingleton<BatchRunner>();

var app = builder.Build();

// The account schema comes up before the first request, so a missing table is a failed deploy
// rather than a failed sign-up.
await AccountsSchema.InitializeAsync(app.Services, CancellationToken.None);

app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health/live");

// The readiness set is empty until the startup temp-file sweep finishes (design 8.4).
app.MapHealthChecks(
    "/health/ready",
    new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

app.MapAccountRoutes();
app.MapAdminRoutes();

app.MapGet("/api/sources", (SourceRegistry registry) =>
    Results.Ok(registry.Capabilities().Select(SourceCapabilitiesDto.From).ToArray()))
    .RequireAuthorization(AccountPolicies.Account);

app.MapPost("/api/search", async (
    SearchRequestDto request,
    HttpContext http,
    SourceRegistry registry,
    CallerAccessor callers,
    QuotaService quota,
    SearchOrchestrator orchestrator,
    DownloadCoordinator downloads,
    TimeProvider clock,
    CancellationToken ct) =>
{
    var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);

    var validation = SearchRequestValidator.Validate(
        new SearchInput(
            request.Keyword,
            request.Country,
            request.From,
            request.To,
            request.ResultsPerSource,
            request.VideoOnly,
            request.Sources),
        DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));

    if (!validation.IsValid || validation.Request is null)
    {
        return Results.ValidationProblem(
            validation.Failures.ToDictionary(failure => failure.Field, failure => new[] { failure.Message }, StringComparer.Ordinal));
    }

    var decision = await quota.TryBeginSearchAsync(account, ct).ConfigureAwait(false);

    if (!decision.Allowed)
    {
        http.Response.Headers.RetryAfter = ((int)Math.Ceiling(decision.RetryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);

        return Results.Json(
            new
            {
                limit = decision.Limit?.ToString(),
                cap = decision.Cap,
                retryAfterSeconds = (int)Math.Ceiling(decision.RetryAfter.TotalSeconds),
                message = QuotaRefusal.Describe(decision),
            },
            statusCode: StatusCodes.Status429TooManyRequests);
    }

    try
    {
        downloads.OnSearchStarted();

        var outcome = await orchestrator.SearchAsync(validation.Request, ct).ConfigureAwait(false);

        var media = registry.Capabilities().ToDictionary(capability => capability.Source, capability => capability.Media);

        return Results.Ok(SearchOutcomeDto.From(outcome, media));
    }
    finally
    {
        quota.EndSearch(account);
    }
}).RequireAuthorization(AccountPolicies.Member);

app.MapPost("/api/downloads", async (
    DownloadRequestDto request,
    HttpContext http,
    CallerAccessor callers,
    QuotaService quota,
    DownloadCoordinator downloads,
    CancellationToken ct) =>
{
    var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);

    // A download is one of today's allowance: reserved before any upstream work, refunded if the
    // source turns out to have no file.
    var reservation = await quota.TryReserveDownloadsAsync(account, 1, ct).ConfigureAwait(false);

    if (!reservation.Allowed)
    {
        http.Response.Headers.RetryAfter = ((int)Math.Ceiling(reservation.RetryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);

        return Results.Json(
            new
            {
                limit = reservation.Limit?.ToString(),
                cap = reservation.Cap,
                message = QuotaRefusal.Describe(reservation),
            },
            statusCode: StatusCodes.Status429TooManyRequests);
    }

    var start = await downloads
        .StartAsync(account.Id.ToString("D"), request.Source, request.InternalKey, ct)
        .ConfigureAwait(false);

    if (start.Job is null)
    {
        await quota.RefundDownloadsAsync(account, 1, ct).ConfigureAwait(false);

        return Results.Json(new DownloadRefusedDto(request.Source.ToString(), start.Refusal ?? "This ad cannot be downloaded."), statusCode: StatusCodes.Status409Conflict);
    }

    return Results.Accepted(
        $"/api/downloads/{start.Job.Id:D}/{start.Job.Token}",
        new DownloadStartedDto(
            start.Job.Id,
            start.Job.Token,
            start.Job.State.ToString(),
            $"/api/downloads/{start.Job.Id:D}/{start.Job.Token}"));
}).RequireAuthorization(AccountPolicies.Member);

app.MapGet("/api/downloads/{jobId:guid}/{token}", async (
    Guid jobId,
    string token,
    HttpContext http,
    CallerAccessor callers,
    QuotaService quota,
    DownloadJobStore jobs,
    TempFileStore files,
    DownloadCoordinator downloads,
    CancellationToken ct) =>
{
    var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
    var job = jobs.Find(jobId, token, account.Id.ToString("D"));

    if (job is null)
    {
        // A job id alone, or another user's token, gets a 404 on every route (criterion 7).
        return Results.NotFound();
    }

    if (job.State is JobState.WaitingForCapacity)
    {
        return Results.Json(
            new { message = "The download capacity is full. Try again in a minute." },
            statusCode: StatusCodes.Status429TooManyRequests);
    }

    if (files.Exists(job.TempPath))
    {
        // A file already on disk is served as it stands: a resumed read, or a completed transfer
        // whose bytes the caller is reading a second time.
        jobs.MarkClientRead(jobId, DateTimeOffset.UtcNow);

        return Results.Stream(
            files.OpenRead(job.TempPath),
            job.ContentType,
            fileDownloadName: job.Id.ToString("D"),
            enableRangeProcessing: true);
    }

    // The transfer holds one of the two download slots, so a third concurrent read is refused
    // rather than queued behind the user's own work.
    var slot = quota.TryBeginDownloadTransfer(account);

    if (!slot.Allowed)
    {
        http.Response.Headers.RetryAfter = ((int)Math.Ceiling(slot.RetryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);

        return Results.Json(
            new { limit = slot.Limit?.ToString(), cap = slot.Cap, message = QuotaRefusal.Describe(slot) },
            statusCode: StatusCodes.Status429TooManyRequests);
    }

    // Nothing on disk yet: the caller's read is the transfer (design 8.3). The response is chunked
    // because the size is only known once the source answers; the status route reports the byte
    // count the relay is writing, which is what the queue panel shows as progress.
    http.Response.ContentType = job.ContentType;
    http.Response.Headers.ContentDisposition = "attachment";

    try
    {
        await downloads.StreamAsync(job, http.Response.Body, ct).ConfigureAwait(false);
    }
    catch (OperationCanceledException)
    {
        // The caller stopped reading; the relay has already deleted the partial file.
    }
    catch (IOException)
    {
        // The connection dropped mid-transfer, which is the same story for the job row.
    }
    finally
    {
        quota.EndDownloadTransfer(account);
    }

    return Results.Empty;
}).RequireAuthorization(AccountPolicies.Member);

// The queue panel's progress: the relay's own byte count for one job, never a guess.
app.MapGet("/api/downloads/{jobId:guid}/{token}/status", async (
    Guid jobId,
    string token,
    HttpContext http,
    CallerAccessor callers,
    DownloadJobStore jobs,
    CancellationToken ct) =>
{
    var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
    var job = jobs.Find(jobId, token, account.Id.ToString("D"));

    return job is null
        ? Results.NotFound()
        : Results.Ok(new DownloadStatusDto(job.State.ToString(), job.BytesWritten, job.BytesExpected, job.LastFault));
}).RequireAuthorization(AccountPolicies.Member);

// The image proxy (PRD 5.2, 5.5): the browser asks us for a thumbnail, never the platform.
app.MapGet("/api/thumb", async (string u, ThumbnailProxy proxy, HttpContext http, CancellationToken ct) =>
{
    var image = await proxy.FetchAsync(u, ct).ConfigureAwait(false);

    if (image is null)
    {
        return Results.NotFound();
    }

    http.Response.Headers.CacheControl = "private, max-age=600";

    return Results.Bytes(image.Bytes, image.ContentType);
}).RequireAuthorization(AccountPolicies.Member);

app.MapDelete("/api/downloads/{jobId:guid}", async (
    Guid jobId,
    HttpContext http,
    CallerAccessor callers,
    DownloadCoordinator downloads,
    CancellationToken ct) =>
{
    var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);

    return downloads.Cancel(jobId, account.Id.ToString("D")) ? Results.NoContent() : Results.NotFound();
}).RequireAuthorization(AccountPolicies.Member);

app.MapBatchRoutes();

app.Run();

/// <summary>Exposed so the integration tests can host the API in-process.</summary>
public partial class Program
{
}
