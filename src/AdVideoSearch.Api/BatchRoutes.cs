using AdVideoSearch.Api.Accounts;
using AdVideoSearch.Application.Common;
using AdVideoSearch.Application;
using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Domain.Ads;
using AdVideoSearch.Domain.Jobs;
using AdVideoSearch.Domain.Sources;
using AdVideoSearch.Domain;
using AdVideoSearch.Infrastructure.Relay;
using Microsoft.AspNetCore.Http.Features;

namespace AdVideoSearch.Api;

/// <summary>
/// The batch routes (design 8.5, M5): create the queue, read its progress, pause it, resume it,
/// cancel it, and stream the archive. The archive route is the one that drives the queue, because
/// design 8.5 makes the client's read the transfer.
/// </summary>
/// <remarks>
/// M6 puts the allowance in front of the queue: a batch reserves one download per item when it is
/// created, so a twenty-item batch cannot start and then run out half way, and a cancel gives back
/// the items that never started.
/// </remarks>
internal static class BatchRoutes
{
    internal static IEndpointRouteBuilder MapBatchRoutes(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapPost("/api/batches", CreateAsync).RequireAuthorization(AccountPolicies.Member);

        app.MapGet("/api/batches/{batchId:guid}", async (
            Guid batchId,
            HttpContext http,
            CallerAccessor callers,
            BatchDownloadService batches,
            CancellationToken ct) =>
        {
            var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
            var batch = batches.Find(batchId, account.Id.ToString("D"));

            return batch is null
                ? Problems.Of(http, StatusCodes.Status404NotFound, ErrorCodes.BatchNotFound, "No batch has that id.")
                : Results.Ok(BatchDto.From(batch, batches.MaxItems));
        }).RequireAuthorization(AccountPolicies.Member);

        app.MapPost("/api/batches/{batchId:guid}/pause", async (
            Guid batchId,
            HttpContext http,
            CallerAccessor callers,
            BatchDownloadService batches,
            CancellationToken ct) =>
        {
            var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
            var batch = batches.Find(batchId, account.Id.ToString("D"));

            if (batch is null)
            {
                return Problems.Of(http, StatusCodes.Status404NotFound, ErrorCodes.BatchNotFound, "No batch has that id.");
            }

            // Pause keeps every file and every place (design 8.3): it is not a cancel.
            return batch.Pause()
                ? Results.Ok(BatchDto.From(batch, batches.MaxItems))
                : Problems.Of(
                    http,
                    StatusCodes.Status409Conflict,
                    ErrorCodes.BatchNotPausable,
                    $"A {batch.State} batch cannot be paused.",
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["state"] = batch.State.ToString() });
        }).RequireAuthorization(AccountPolicies.Member);

        app.MapPost("/api/batches/{batchId:guid}/resume", async (
            Guid batchId,
            HttpContext http,
            CallerAccessor callers,
            BatchDownloadService batches,
            CancellationToken ct) =>
        {
            var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
            var batch = batches.Find(batchId, account.Id.ToString("D"));

            if (batch is null)
            {
                return Problems.Of(http, StatusCodes.Status404NotFound, ErrorCodes.BatchNotFound, "No batch has that id.");
            }

            return batch.Resume()
                ? Results.Ok(BatchDto.From(batch, batches.MaxItems))
                : Problems.Of(
                    http,
                    StatusCodes.Status409Conflict,
                    ErrorCodes.BatchNotResumable,
                    $"A {batch.State} batch cannot be resumed.",
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["state"] = batch.State.ToString() });
        }).RequireAuthorization(AccountPolicies.Member);

        app.MapDelete("/api/batches/{batchId:guid}", async (
            Guid batchId,
            HttpContext http,
            CallerAccessor callers,
            QuotaService quota,
            BatchDownloadService batches,
            CancellationToken ct) =>
        {
            var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
            var batch = batches.Find(batchId, account.Id.ToString("D"));

            if (batch is null || !batch.Cancel())
            {
                return Problems.Of(http, StatusCodes.Status404NotFound, ErrorCodes.BatchNotFound, "No batch has that id.");
            }

            // The items that never started cost nothing upstream, so their allowance goes back.
            await quota.RefundDownloadsAsync(account, batch.UnstartedCount, ct).ConfigureAwait(false);

            return Results.NoContent();
        }).RequireAuthorization(AccountPolicies.Member);

        app.MapGet("/api/batches/{batchId:guid}/zip", async (
            Guid batchId,
            HttpContext http,
            CallerAccessor callers,
            QuotaService quota,
            BatchDownloadService batches,
            BatchRunner runner,
            TimeProvider clock,
            CancellationToken ct) =>
        {
            var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);
            var batch = batches.Find(batchId, account.Id.ToString("D"));

            if (batch is null)
            {
                return Problems.Of(http, StatusCodes.Status404NotFound, ErrorCodes.BatchNotFound, "No batch has that id.");
            }

            if (batch.State is BatchState.Completed or BatchState.Cancelled or BatchState.Failed)
            {
                return Problems.Of(
                    http,
                    StatusCodes.Status409Conflict,
                    ErrorCodes.BatchNothingToStream,
                    $"This batch is {batch.State} and has nothing left to stream.",
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["state"] = batch.State.ToString() });
            }

            if (batch.IsRunning)
            {
                return Problems.Of(
                    http,
                    StatusCodes.Status409Conflict,
                    ErrorCodes.BatchAlreadyDownloading,
                    "This batch is already downloading.");
            }

            // One archive is one download in flight, whatever it holds: the items are fetched one
            // at a time by the runner.
            var slot = await quota.TryBeginDownloadTransferAsync(account, ct).ConfigureAwait(false);

            if (!slot.Allowed)
            {
                return Problems.Quota(http, slot);
            }

            try
            {
                // The archive has no length: entries are written as they complete, so the response is
                // chunked from the first byte (design 8.5).
                //
                // ZipArchive writes its central directory synchronously when it is disposed, and the
                // response body refuses synchronous writes by default. Allowing them on this one route
                // is the alternative to buffering the archive, which is the thing design 8.5 forbids.
                if (http.Features.Get<IHttpBodyControlFeature>() is { } body)
                {
                    body.AllowSynchronousIO = true;
                }

                http.Response.ContentType = "application/zip";
                http.Response.Headers.ContentDisposition = BatchNaming.ContentDisposition(batch.Name, clock.GetUtcNow());

                await runner.ArchiveAsync(batch, http.Response.Body, ct).ConfigureAwait(false);
                await http.Response.Body.FlushAsync(ct).ConfigureAwait(false);

                return Results.Empty;
            }
            finally
            {
                quota.EndDownloadTransfer(account);
            }
        }).RequireAuthorization(AccountPolicies.Member);

        return app;
    }

    private static async Task<IResult> CreateAsync(
        BatchRequestDto request,
        HttpContext http,
        CallerAccessor callers,
        QuotaService quota,
        BatchDownloadService batches,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var account = await callers.RequireAsync(http, ct).ConfigureAwait(false);

        var items = request.Items ?? [];

        var specs = items.Select(item => new BatchItemSpec(
            new AdRef(item.Source, item.Surface ?? SurfaceFor(item.Source), item.InternalKey),
            string.IsNullOrWhiteSpace(item.Label) ? item.InternalKey : item.Label,
            item.AdId,
            string.IsNullOrWhiteSpace(item.Advertiser) ? "Unknown advertiser" : item.Advertiser,
            item.FirstShown)).ToArray();

        if (batches.Validate(specs) is { } refusal)
        {
            return specs.Length == 0
                ? Problems.Of(http, StatusCodes.Status409Conflict, ErrorCodes.BatchEmpty, refusal)
                : Problems.Of(
                    http,
                    StatusCodes.Status409Conflict,
                    ErrorCodes.BatchTooManyItems,
                    refusal,
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["requested"] = specs.Length,
                        ["maxItems"] = batches.MaxItems,
                    });
        }

        if (specs.Length > 0)
        {
            // One download per item, reserved before the queue exists: a batch that ran out of
            // allowance half way would produce an archive that looks complete and is not.
            var reservation = await quota.TryReserveDownloadsAsync(account, specs.Length, ct).ConfigureAwait(false);

            if (!reservation.Allowed)
            {
                return Problems.Quota(http, reservation, specs.Length);
            }
        }

        var created = batches.Create(account.Id.ToString("D"), request.Name ?? "ad-video-batch", specs);

        if (created.Batch is null)
        {
            await quota.RefundDownloadsAsync(account, specs.Length, ct).ConfigureAwait(false);

            return Problems.Of(
                http,
                StatusCodes.Status409Conflict,
                ErrorCodes.BatchEmpty,
                created.Refusal ?? "The batch was refused.");
        }

        var dto = BatchDto.From(created.Batch, batches.MaxItems);

        return Results.Created($"/api/batches/{created.Batch.Id:D}", dto);
    }

    /// <summary>
    /// The surface an item targets when the client does not name one. The search grid carries a
    /// source per card and not a surface, because a card came from whichever surface answered the
    /// search, so the default is the surface this build searches.
    /// </summary>
    private static SourceSurface SurfaceFor(SourceId source) => source switch
    {
        SourceId.Meta => SourceSurface.AdLibrary,
        SourceId.Google => SourceSurface.TransparencyCenter,
        SourceId.TikTok => SourceSurface.CreativeCenter,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "No default surface for this source."),
    };
}
