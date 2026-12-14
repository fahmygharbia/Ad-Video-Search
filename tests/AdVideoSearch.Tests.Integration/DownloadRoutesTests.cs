using System.Net;
using System.Net.Http.Json;
using AdVideoSearch.Infrastructure.Relay;
using AdVideoSearch.Tests.Integration.Accounts;
using Microsoft.Extensions.DependencyInjection;

namespace AdVideoSearch.Tests.Integration;

/// <summary>
/// The download routes as the browser meets them: the labelled gap for a source with no file, the
/// owner check on every route, and the startup sweep that has to finish before readiness passes.
/// </summary>
public sealed class DownloadRoutesTests : IClassFixture<AccountsApiFactory>
{
    private readonly AccountsApiFactory _factory;

    public DownloadRoutesTests(AccountsApiFactory factory) => _factory = factory;

    [Fact]
    public async Task A_google_card_is_refused_with_the_labelled_gap()
    {
        var account = await AccountClient.RegisterAsync(_factory);

        using var response = await account.Http.PostAsJsonAsync(
            "/api/downloads",
            new { source = "Google", internalKey = "google:CR17026213791227969537" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.Contains("no downloadable file", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_user_cannot_reach_a_job_that_exists()
    {
        var owner = await AccountClient.RegisterAsync(_factory);
        var stranger = await AccountClient.RegisterAsync(_factory);

        using var scope = _factory.Services.CreateScope();
        var jobs = scope.ServiceProvider.GetRequiredService<DownloadJobStore>();
        var files = scope.ServiceProvider.GetRequiredService<TempFileStore>();

        var job = jobs.Create(
            owner.Id.ToString("D"),
            new Uri("https://cdn.example.com/media/1.mp4"),
            "video/mp4",
            supportsRange: true,
            DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(60),
            (id, token) => files.CreatePath(id, token));

        using (var stream = files.OpenAppend(job.TempPath))
        {
            stream.Write([1, 2, 3, 4]);
        }

        // The owner with the token reads it.
        using var ownerResponse = await owner.Http.GetAsync($"/api/downloads/{job.Id:D}/{job.Token}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, ownerResponse.StatusCode);
        Assert.Equal(4, (await ownerResponse.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken)).Length);

        // Another user with the same token does not.
        using var strangerResponse = await stranger.Http.GetAsync($"/api/downloads/{job.Id:D}/{job.Token}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, strangerResponse.StatusCode);

        // A job id alone does not.
        using var guessResponse = await owner.Http.GetAsync($"/api/downloads/{job.Id:D}", TestContext.Current.CancellationToken);
        Assert.True(
            guessResponse.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed,
            guessResponse.StatusCode.ToString());
    }

    [Fact]
    public async Task Readiness_passes_only_after_the_startup_sweep_empties_the_temp_root()
    {
        // A file left by a process that died, planted before the app starts.
        var root = Path.Combine(Path.GetTempPath(), "advideosearch-crash-tests", Guid.NewGuid().ToString("N"));
        var orphan = Path.Combine(root, Guid.NewGuid().ToString("D"));
        Directory.CreateDirectory(orphan);
        var orphanFile = Path.Combine(orphan, "crash-token.part");
        await File.WriteAllBytesAsync(orphanFile, new byte[128], TestContext.Current.CancellationToken);

        using var factory = _factory.WithWebHostBuilder(builder => builder.UseSetting("Relay:TempRoot", root));
        using var client = factory.CreateClient();

        HttpResponseMessage? ready = null;

        for (var attempt = 0; attempt < 100; attempt++)
        {
            ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

            if (ready.StatusCode == HttpStatusCode.OK)
            {
                break;
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.NotNull(ready);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.False(File.Exists(orphanFile), "the startup sweep must remove the orphan before readiness passes");
        Assert.Empty(Directory.GetFiles(root, "*.part", SearchOption.AllDirectories));
    }
}
