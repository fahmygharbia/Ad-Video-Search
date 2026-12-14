using AdVideoSearch.Application.Common;
using AdVideoSearch.Domain.Accounts;
using System.Globalization;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// The refusal a spent allowance produces: a stable code, the numbers the message needs, and an
/// English sentence for logs and curl. The screen builds its own sentence from the code, because the
/// product ships in three languages and a refusal the API worded is a refusal the client cannot
/// translate.
/// </summary>
public static class QuotaRefusal
{
    public static Refusal Describe(QuotaDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);

        return decision.Limit switch
        {
            QuotaLimit.SearchesPerHour => Refusal.Of(
                ErrorCodes.QuotaSearchesPerHour,
                $"You have used all {Count(decision.Cap)} searches for this hour. The next one unlocks in {Wait(decision.RetryAfter)}.",
                Values(decision, new Dictionary<string, object?>(StringComparer.Ordinal) { ["window"] = "hour" })),
            QuotaLimit.SearchesPerDay => Refusal.Of(
                ErrorCodes.QuotaSearchesPerDay,
                $"You have used all {Count(decision.Cap)} searches for today. The allowance renews at midnight UTC.",
                Values(decision, new Dictionary<string, object?>(StringComparer.Ordinal) { ["window"] = "day" })),
            QuotaLimit.DownloadsPerDay => Refusal.Of(
                ErrorCodes.QuotaDownloadsPerDay,
                $"You have used all {Count(decision.Cap)} downloads for today. The allowance renews at midnight UTC.",
                Values(decision, new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["window"] = "day",
                    ["remaining"] = decision.Remaining,
                })),
            QuotaLimit.ConcurrentSearches => Refusal.Of(
                ErrorCodes.QuotaConcurrentSearches,
                "Another search of yours is still running. This plan runs one search at a time, so wait for it to finish.",
                Values(decision, null)),
            QuotaLimit.ConcurrentDownloads => Refusal.Of(
                ErrorCodes.QuotaConcurrentDownloads,
                $"You already have {Count(decision.Cap)} downloads running. Wait for one to finish before starting another.",
                Values(decision, null)),
            _ => Refusal.Of(ErrorCodes.QuotaSearchesPerHour, "This request is over the limit for your account.", Values(decision, null)),
        };
    }

    /// <summary>The batch refusal, which says how many it asked for as well as how many are left.</summary>
    public static Refusal DescribeBatch(QuotaDecision decision, int requested)
    {
        ArgumentNullException.ThrowIfNull(decision);

        if (decision.Limit is not QuotaLimit.DownloadsPerDay)
        {
            return Describe(decision);
        }

        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["window"] = "day",
            ["limit"] = decision.Limit?.ToString(),
            ["cap"] = decision.Cap,
            ["remaining"] = decision.Remaining,
            ["requested"] = requested,
            ["retryAfterSeconds"] = Seconds(decision.RetryAfter),
        };

        return Refusal.Of(
            ErrorCodes.QuotaDownloadsPerDay,
            $"This batch needs {Count(requested)} downloads and you have {Count(decision.Remaining ?? 0)} left today. " +
            "The allowance renews at midnight UTC, or select fewer ads.",
            values);
    }

    private static Dictionary<string, object?> Values(QuotaDecision decision, Dictionary<string, object?>? extra)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["limit"] = decision.Limit?.ToString(),
            ["cap"] = decision.Cap,
            ["retryAfterSeconds"] = Seconds(decision.RetryAfter),
        };

        if (extra is not null)
        {
            foreach (var pair in extra)
            {
                values[pair.Key] = pair.Value;
            }
        }

        return values;
    }

    private static int Seconds(TimeSpan retryAfter) => (int)Math.Ceiling(Math.Max(0, retryAfter.TotalSeconds));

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
