using System.Net;
using System.Net.Http.Json;
using AdVideoSearch.Api;
using AdVideoSearch.Api.Accounts;

namespace AdVideoSearch.Tests.Integration.Accounts;

/// <summary>
/// The limits as the server enforces them, over HTTP: the hour, the day, the download allowance,
/// the in-flight caps and the ramp. Every refusal is asserted for its sentence as well as its
/// status, because a refusal a user cannot act on is the failure this milestone exists to prevent.
/// </summary>
public sealed class QuotaEnforcementTests
{
    [Fact]
    public async Task The_twentieth_search_of_the_hour_is_allowed_and_the_twenty_first_is_refused()
    {
        using var factory = new AccountsApiFactory(new AccountsApiOptions(SearchesPerHour: 20, SearchesPerDay: 1_000));
        var account = await AccountClient.RegisterAsync(factory);

        for (var attempt = 1; attempt <= 20; attempt++)
        {
            using var allowed = await account.SearchAsync();

            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var refused = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.True(refused.Headers.RetryAfter?.Delta > TimeSpan.Zero);

        var body = await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("SearchesPerHour", body, StringComparison.Ordinal);
        Assert.Contains("used all 20 searches for this hour", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_daily_search_limit_refuses_one_past_it()
    {
        using var factory = new AccountsApiFactory(new AccountsApiOptions(SearchesPerHour: 100, SearchesPerDay: 3));
        var account = await AccountClient.RegisterAsync(factory);

        for (var attempt = 1; attempt <= 3; attempt++)
        {
            using var allowed = await account.SearchAsync();

            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var refused = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("used all 3 searches for today", await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_search_while_one_is_running_is_refused_and_the_first_still_finishes()
    {
        var gate = new GatedFetcher(AccountsApiFactory.Recorded());

        using var factory = new AccountsApiFactory(new AccountsApiOptions(), gate);
        var account = await AccountClient.RegisterAsync(factory);

        var first = account.SearchAsync();

        await gate.Waiting.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        using var second = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Contains("one search at a time", await second.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        gate.Release();

        using var finished = await first;

        Assert.Equal(HttpStatusCode.OK, finished.StatusCode);

        // The slot is free again once the first search ends.
        using var third = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.OK, third.StatusCode);
    }

    [Fact]
    public async Task The_download_allowance_counts_every_item_of_a_batch()
    {
        using var factory = new AccountsApiFactory(new AccountsApiOptions(DownloadsPerDay: 10));
        var account = await AccountClient.RegisterAsync(factory);

        using var created = await account.CreateBatchAsync(8);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var usage = await account.MeAsync();

        Assert.Equal(8, usage.Usage.DownloadsToday);
    }

    [Fact]
    public async Task A_batch_that_does_not_fit_is_refused_with_the_number_left()
    {
        using var factory = new AccountsApiFactory(new AccountsApiOptions(DownloadsPerDay: 10));
        var account = await AccountClient.RegisterAsync(factory);

        using var first = await account.CreateBatchAsync(8);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var refused = await account.CreateBatchAsync(5);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);

        var body = await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Contains("needs 5 downloads and you have 2 left", body, StringComparison.Ordinal);
        Assert.Contains("DownloadsPerDay", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_batch_over_the_item_cap_is_refused_for_its_size_not_for_its_quota()
    {
        using var factory = new AccountsApiFactory(new AccountsApiOptions(DownloadsPerDay: 5));
        var account = await AccountClient.RegisterAsync(factory);

        using var refused = await account.CreateBatchAsync(21);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("holds up to 20 ads", await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        // Nothing was reserved: the whole allowance is still there.
        var usage = await account.MeAsync();

        Assert.Equal(0, usage.Usage.DownloadsToday);
    }

    [Fact]
    public async Task Cancelling_a_batch_gives_back_the_items_that_never_started()
    {
        using var factory = new AccountsApiFactory(new AccountsApiOptions(DownloadsPerDay: 10));
        var account = await AccountClient.RegisterAsync(factory);

        using var created = await account.CreateBatchAsync(5);

        var batchId = (await created.Content.ReadFromJsonAsync<BatchCreatedDto>(TestContext.Current.CancellationToken))!.BatchId;

        Assert.Equal(5, (await account.MeAsync()).Usage.DownloadsToday);

        using var cancelled = await account.Http.DeleteAsync($"/api/batches/{batchId:D}", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        Assert.Equal(0, (await account.MeAsync()).Usage.DownloadsToday);
    }

    [Fact]
    public async Task A_download_the_source_refuses_does_not_spend_the_allowance()
    {
        using var factory = new AccountsApiFactory(new AccountsApiOptions(DownloadsPerDay: 10));
        var account = await AccountClient.RegisterAsync(factory);

        // Google hands back no file at all, which is a refusal rather than a download.
        using var refused = await account.DownloadAsync();

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(0, (await account.MeAsync()).Usage.DownloadsToday);
    }

    [Fact]
    public async Task A_single_download_is_counted_and_refused_once_the_allowance_is_spent()
    {
        using var media = new TestMediaHost();
        using var factory = new AccountsApiFactory(new AccountsApiOptions(DownloadsPerDay: 2), media: Stub(media));
        var account = await AccountClient.RegisterAsync(factory);

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            using var started = await account.DownloadAsync($"google:CR{attempt}");

            Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        }

        using var refused = await account.DownloadAsync("google:CR3");

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("used all 2 downloads for today", await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_third_download_in_flight_is_refused_while_two_are_running()
    {
        using var media = new TestMediaHost(gated: true);
        using var factory = new AccountsApiFactory(new AccountsApiOptions(DownloadsPerDay: 10), media: Stub(media));
        var account = await AccountClient.RegisterAsync(factory);

        var jobs = new List<DownloadStartedDto>();

        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var started = await account.DownloadAsync($"google:CR{attempt}");

            Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);

            jobs.Add((await started.Content.ReadFromJsonAsync<DownloadStartedDto>(TestContext.Current.CancellationToken))!);
        }

        var reads = jobs
            .Select(job => account.Http.GetAsync($"/api/downloads/{job.JobId:D}/{job.Token}", TestContext.Current.CancellationToken))
            .ToArray();

        // Two transfers are now streaming and held by the media host. The third cannot get a slot,
        // so it is the only read that can answer without a release.
        await media.WaitForRequestsAsync(2);

        var refusedTask = await Task.WhenAny(reads);
        using var refused = await refusedTask;

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains(
            "already have 2 downloads running",
            await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken),
            StringComparison.Ordinal);

        media.Release.Release(2);

        foreach (var read in reads.Where(read => !ReferenceEquals(read, refusedTask)))
        {
            using var completed = await read;

            Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        }
    }

    [Fact]
    public async Task A_new_account_is_held_to_half_the_limits_until_the_ramp_ends()
    {
        using var factory = new AccountsApiFactory(new AccountsApiOptions(RampDays: 7, SearchesPerHour: 20, SearchesPerDay: 40));
        var account = await AccountClient.RegisterAsync(factory);

        var ramping = await account.MeAsync();

        Assert.Equal(10, ramping.Usage.SearchesPerHour);
        Assert.Equal(20, ramping.Usage.SearchesPerDay);
        Assert.Equal(15, ramping.Usage.DownloadsPerDay);

        for (var attempt = 1; attempt <= 10; attempt++)
        {
            using var allowed = await account.SearchAsync();

            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var refused = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("used all 10 searches for this hour", await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        // A week later the full numbers apply, and the counters start a new hour with them.
        factory.Clock.Advance(TimeSpan.FromDays(8));

        Assert.Equal(20, (await account.MeAsync()).Usage.SearchesPerHour);

        using var allowedAgain = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.OK, allowedAgain.StatusCode);
    }

    [Fact]
    public async Task The_hour_window_renews_with_the_clock()
    {
        using var factory = new AccountsApiFactory(new AccountsApiOptions(SearchesPerHour: 2, SearchesPerDay: 1_000));
        var account = await AccountClient.RegisterAsync(factory);

        using var first = await account.SearchAsync();
        using var second = await account.SearchAsync();
        using var refused = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);

        factory.Clock.Advance(TimeSpan.FromHours(1));

        using var nextHour = await account.SearchAsync();

        Assert.Equal(HttpStatusCode.OK, nextHour.StatusCode);
    }

    private static StubMediaAdapter Stub(TestMediaHost media) => new() { MediaUrl = media.Url };
}

/// <summary>The batch id from a create, which is all these tests need from it.</summary>
internal sealed record BatchCreatedDto(Guid BatchId);
