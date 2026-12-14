using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Tests.Unit.Accounts;

/// <summary>
/// The in-flight slots: one search and two downloads per user, which is what stops one user's
/// burst from consuming a source's whole allowance.
/// </summary>
public sealed class ConcurrencyLimiterTests
{
    private static readonly Guid User = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public void A_search_slot_is_exclusive()
    {
        var limiter = new ConcurrencyLimiter();

        Assert.True(limiter.TryAcquire(User, UsageKind.Search, 1));
        Assert.False(limiter.TryAcquire(User, UsageKind.Search, 1));
        Assert.Equal(1, limiter.Held(User, UsageKind.Search));
    }

    [Fact]
    public void Two_download_slots_are_available_and_the_third_is_not()
    {
        var limiter = new ConcurrencyLimiter();

        Assert.True(limiter.TryAcquire(User, UsageKind.Download, 2));
        Assert.True(limiter.TryAcquire(User, UsageKind.Download, 2));
        Assert.False(limiter.TryAcquire(User, UsageKind.Download, 2));

        limiter.Release(User, UsageKind.Download);

        Assert.True(limiter.TryAcquire(User, UsageKind.Download, 2));
    }

    [Fact]
    public void Searches_and_downloads_are_counted_separately()
    {
        var limiter = new ConcurrencyLimiter();

        Assert.True(limiter.TryAcquire(User, UsageKind.Search, 1));
        Assert.True(limiter.TryAcquire(User, UsageKind.Download, 2));

        Assert.Equal(1, limiter.Held(User, UsageKind.Search));
        Assert.Equal(1, limiter.Held(User, UsageKind.Download));
    }

    [Fact]
    public void One_user_cannot_take_another_users_slot()
    {
        var limiter = new ConcurrencyLimiter();
        var other = Guid.Parse("33333333-3333-3333-3333-333333333333");

        Assert.True(limiter.TryAcquire(User, UsageKind.Search, 1));
        Assert.True(limiter.TryAcquire(other, UsageKind.Search, 1));

        Assert.Equal(1, limiter.Held(User, UsageKind.Search));
        Assert.Equal(1, limiter.Held(other, UsageKind.Search));
    }

    [Fact]
    public void Releasing_more_than_was_taken_never_goes_negative()
    {
        var limiter = new ConcurrencyLimiter();

        limiter.Release(User, UsageKind.Search);
        limiter.Release(User, UsageKind.Search);

        Assert.Equal(0, limiter.Held(User, UsageKind.Search));

        Assert.True(limiter.TryAcquire(User, UsageKind.Search, 1));
    }

    [Fact]
    public async Task Concurrent_acquisitions_never_exceed_the_cap()
    {
        var limiter = new ConcurrencyLimiter();
        var granted = 0;

        var attempts = Enumerable.Range(0, 50).Select(_ => Task.Run(() =>
        {
            if (limiter.TryAcquire(User, UsageKind.Search, 1))
            {
                Interlocked.Increment(ref granted);
            }
        }));

        await Task.WhenAll(attempts);

        Assert.Equal(1, granted);
        Assert.Equal(1, limiter.Held(User, UsageKind.Search));
    }
}
