using System.Globalization;
using AdSearch.Domain;

namespace AdSearch.Application.Accounts;

/// <summary>
/// The sentence a refused request carries. Every refusal names the limit it hit and what the user
/// can do about it, because a 429 with no sentence reads as "the product is broken".
/// </summary>
public static class QuotaRefusal
{
    public static string Describe(QuotaDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);

        return decision.Limit switch
        {
            QuotaLimit.SearchesPerHour =>
                $"You have used all {Count(decision.Cap)} searches for this hour. The next one unlocks in {Wait(decision.RetryAfter)}.",
            QuotaLimit.SearchesPerDay =>
                $"You have used all {Count(decision.Cap)} searches for today. The allowance renews at midnight UTC.",
            QuotaLimit.DownloadsPerDay =>
                $"You have used all {Count(decision.Cap)} downloads for today. The allowance renews at midnight UTC.",
            QuotaLimit.ConcurrentSearches =>
                "Another search of yours is still running. This plan runs one search at a time, so wait for it to finish.",
            QuotaLimit.ConcurrentDownloads =>
                $"You already have {Count(decision.Cap)} downloads running. Wait for one to finish before starting another.",
            _ => "This request is over the limit for your account.",
        };
    }

    /// <summary>The batch sentence, which says how many are left rather than only that it was refused.</summary>
    public static string DescribeBatch(QuotaDecision decision, int requested)
    {
        ArgumentNullException.ThrowIfNull(decision);

        if (decision.Limit is not QuotaLimit.DownloadsPerDay)
        {
            return Describe(decision);
        }

        return $"This batch needs {Count(requested)} downloads and you have {Count(decision.Remaining ?? 0)} left today. " +
            "The allowance renews at midnight UTC, or select fewer ads.";
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Wait(TimeSpan retryAfter)
    {
        if (retryAfter <= TimeSpan.Zero)
        {
            return "a moment";
        }

        var minutes = (int)Math.Ceiling(retryAfter.TotalMinutes);

        return minutes <= 1 ? "under a minute" : $"{Count(minutes)} minutes";
    }
}
