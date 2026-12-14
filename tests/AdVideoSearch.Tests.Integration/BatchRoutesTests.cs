using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AdVideoSearch.Tests.Integration.Accounts;

namespace AdVideoSearch.Tests.Integration;

/// <summary>
/// The batch routes as a browser meets them (design 8.5, M5): create the queue, read its progress,
/// and find out that a source with no file produces a manifest and a sentence rather than a broken
/// archive. The media path itself is exercised in AdVideoSearch.Tests.Relay, against a real HTTP host.
/// </summary>
public sealed class BatchRoutesTests : IClassFixture<AccountsApiFactory>
{
    private readonly AccountsApiFactory _factory;

    public BatchRoutesTests(AccountsApiFactory factory) => _factory = factory;

    private static object GoogleBatch(int count) => new
    {
        name = "test-batch",
        items = Enumerable.Range(1, count).Select(index => new
        {
            source = "Google",
            surface = "TransparencyCenter",
            internalKey = $"google:CR{index}",
            label = $"Advertiser {index}",
            adId = $"CR{index}",
            advertiser = $"Advertiser {index}",
            firstShown = "2026-11-01",
        }).ToArray(),
    };

    [Fact]
    public async Task A_batch_is_created_in_order_and_its_items_say_the_source_has_no_file()
    {
        var owner = await AccountClient.RegisterAsync(_factory);

        using var created = await owner.Http.PostAsJsonAsync("/api/batches", GoogleBatch(3), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var body = JsonDocument.Parse(await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var batchId = body.RootElement.GetProperty("batchId").GetString();

        Assert.NotNull(batchId);
        Assert.Equal("Queued", body.RootElement.GetProperty("state").GetString());
        Assert.Equal(20, body.RootElement.GetProperty("maxItems").GetInt32());
        Assert.Equal($"/api/batches/{batchId}/zip", body.RootElement.GetProperty("zipUrl").GetString());

        var items = body.RootElement.GetProperty("items");

        Assert.Equal(3, items.GetArrayLength());
        Assert.Equal(1, items[0].GetProperty("position").GetInt32());
        Assert.Equal("google:CR1", items[0].GetProperty("internalKey").GetString());
        Assert.Equal("google:CR3", items[2].GetProperty("internalKey").GetString());
    }

    [Fact]
    public async Task A_batch_above_the_cap_is_refused_with_a_sentence()
    {
        var owner = await AccountClient.RegisterAsync(_factory);

        using var response = await owner.Http.PostAsJsonAsync("/api/batches", GoogleBatch(21), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("up to 20", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_archive_of_a_batch_with_no_downloadable_file_is_a_manifest_and_nothing_else()
    {
        var owner = await AccountClient.RegisterAsync(_factory);

        using var created = await owner.Http.PostAsJsonAsync("/api/batches", GoogleBatch(2), TestContext.Current.CancellationToken);
        var batchId = JsonDocument
            .Parse(await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .RootElement.GetProperty("batchId").GetString();

        using var zip = await owner.Http.GetAsync($"/api/batches/{batchId}/zip", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, zip.StatusCode);
        Assert.Equal("application/zip", zip.Content.Headers.ContentType?.MediaType);
        Assert.Contains("filename*=UTF-8''", zip.Content.Headers.ContentDisposition?.ToString() ?? string.Empty, StringComparison.Ordinal);

        using var archive = new ZipArchive(new MemoryStream(await zip.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)), ZipArchiveMode.Read);

        // Both manifests, and no media entry: the source has no file, and the archive says so rather
        // than shipping an empty video.
        Assert.Equal(2, archive.Entries.Count);
        Assert.Equal("manifest.csv", archive.Entries[0].FullName);
        Assert.Equal("manifest.json", archive.Entries[1].FullName);

        using var manifest = new StreamReader(archive.Entries[0].Open());
        var csv = await manifest.ReadToEndAsync(TestContext.Current.CancellationToken);

        Assert.Contains("Refused", csv, StringComparison.Ordinal);

        // A second archive of a finished batch is refused: there is nothing left to stream.
        using var again = await owner.Http.GetAsync($"/api/batches/{batchId}/zip", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Another_user_cannot_see_or_cancel_a_batch()
    {
        var owner = await AccountClient.RegisterAsync(_factory);
        var stranger = await AccountClient.RegisterAsync(_factory);

        using var created = await owner.Http.PostAsJsonAsync("/api/batches", GoogleBatch(1), TestContext.Current.CancellationToken);
        var batchId = JsonDocument
            .Parse(await created.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))
            .RootElement.GetProperty("batchId").GetString();

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Http.GetAsync($"/api/batches/{batchId}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Http.PostAsync($"/api/batches/{batchId}/pause", null, TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Http.DeleteAsync($"/api/batches/{batchId}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.Http.GetAsync($"/api/batches/{batchId}/zip", TestContext.Current.CancellationToken)).StatusCode);

        // The owner can pause it, and a pause of a queued batch is a real state change.
        using var paused = await owner.Http.PostAsync($"/api/batches/{batchId}/pause", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, paused.StatusCode);

        using var cancelled = await owner.Http.DeleteAsync($"/api/batches/{batchId}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);

        // A cancelled batch cannot be resumed.
        using var resume = await owner.Http.PostAsync($"/api/batches/{batchId}/resume", null, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, resume.StatusCode);
    }
}
