using AdSearch.Api.Accounts;
using AdSearch.Application.Accounts;
using AdSearch.Domain;
using AdSearch.Relay;
using Microsoft.AspNetCore.Http.Features;

namespace AdSearch.Api;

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

            return batch is null ? Results.NotFound() : Results.Ok(BatchDto.From(batch, batches.MaxItems));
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
                return Results.NotFound();
            }

            // Pause keeps every file and every place (design 8.3): it is not a cancel.
            return batch.Pause()
                ? Results.Ok(BatchDto.From(batch, batches.MaxItems))
                : Results.Json(
                    new { reason = $"A {batch.State} batch cannot be paused." },
                    statusCode: StatusCodes.Status409Conflict);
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
                return Results.NotFound();
            }

            return batch.Resume()
                ? Results.Ok(BatchDto.From(batch, batches.MaxItems))
                : Results.Json(
                    new { reason = $"A {batch.State} batch cannot be resumed." },
                    statusCode: StatusCodes.Status409Conflict);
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
                return Results.NotFound();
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
                return Results.NotFound();
            }

            if (batch.State is BatchState.Completed or BatchState.Cancelled or BatchState.Failed)
            {
                return Results.Json(
                    new { reason = $"This batch is {batch.State} and has nothing left to stream." },
                    statusCode: StatusCodes.Status409Conflict);
            }

            if (batch.IsRunning)
            {
                return Results.Json(
                    new { reason = "This batch is already downloading." },
                    statusCode: StatusCodes.Status409Conflict);
            }

            // One archive is one download in flight, whatever it holds: the items are fetched one
            // at a time by the runner.
            var slot = quota.TryBeginDownloadTransfer(account);

            if (!slot.Allowed)
            {
                http.Response.Headers.RetryAfter = ((int)Math.Ceiling(slot.RetryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);

                return Results.Json(
                    new { limit = slot.Limit?.ToString(), cap = slot.Cap, message = QuotaRefusal.Describe(slot) },
                    statusCode: StatusCodes.Status429TooManyRequests);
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
            return Results.Json(new { reason = refusal }, statusCode: StatusCodes.Status409Conflict);
        }

        if (specs.Length > 0)
        {
            // One download per item, reserved before the queue exists: a batch that ran out of
            // allowance half way would produce an archive that looks complete and is not.
            var reservation = await quota.TryReserveDownloadsAsync(account, specs.Length, ct).ConfigureAwait(false);

            if (!reservation.Allowed)
            {
                http.Response.Headers.RetryAfter = ((int)Math.Ceiling(reservation.RetryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);

                return Results.Json(
                    new
                    {
                        limit = reservation.Limit?.ToString(),
                        cap = reservation.Cap,
                        remaining = reservation.Remaining,
                        reason = QuotaRefusal.DescribeBatch(reservation, specs.Length),
                    },
                    statusCode: StatusCodes.Status429TooManyRequests);
            }
        }

        var created = batches.Create(account.Id.ToString("D"), request.Name ?? "ad-video-batch", specs);

        if (created.Batch is null)
        {
            await quota.RefundDownloadsAsync(account, specs.Length, ct).ConfigureAwait(false);

            return Results.Json(new { reason = created.Refusal }, statusCode: StatusCodes.Status409Conflict);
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
