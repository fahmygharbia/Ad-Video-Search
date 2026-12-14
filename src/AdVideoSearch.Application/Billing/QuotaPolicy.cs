using AdVideoSearch.Application.Accounts;

namespace AdVideoSearch.Application.Billing;

/// <summary>
/// Turns the plan an account is on into the numbers the gate enforces. This is the one place the
/// ramp is decided, so the usage meter and every refusal count the same way.
/// </summary>
/// <remarks>
/// The design's ramp halves the counters for a new account's first week. It applies to the free plan
/// only: the ramp exists to stop a fresh free account being used as a bulk client, and halving what
/// a paid plan grants would be charging for less than the plan says. A paid subscription is itself
/// evidence that someone is not an anonymous bulk client.
/// </remarks>
public static class QuotaPolicy
{
    public static QuotaLimits Limits(EffectivePlan effective, TimeSpan accountAge, QuotaOptions options)
    {
        ArgumentNullException.ThrowIfNull(effective);
        ArgumentNullException.ThrowIfNull(options);

        var ramped = IsRamping(effective, accountAge, options);
        var quota = ramped ? effective.Plan.Quota.Half() : effective.Plan.Quota;

        return new QuotaLimits(
            quota.SearchesPerHour,
            quota.SearchesPerDay,
            quota.DownloadsPerDay,
            options.ConcurrentSearches,
            options.ConcurrentDownloads,
            effective.Plan.Code,
            ramped);
    }

    private static bool IsRamping(EffectivePlan effective, TimeSpan accountAge, QuotaOptions options) =>
        options.NewAccountRampDays > 0
        && effective.Plan.IsFree
        && accountAge < TimeSpan.FromDays(options.NewAccountRampDays);
}
