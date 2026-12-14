namespace AdVideoSearch.Domain.Billing;

/// <summary>
/// What a plan grants: the three counters the quota gate enforces. A plan is the only place these
/// numbers live now, so an administrator changing a plan changes what the gate enforces without a
/// deploy and without a line of code.
/// </summary>
/// <remarks>
/// Concurrency is not here on purpose. One search and two downloads in flight is the rule that
/// protects the sources from one user's burst (PRD 10.2), and it is the same for every plan: it is
/// a floor under the product's politeness, not something a plan can sell.
/// </remarks>
public sealed record PlanQuota(int SearchesPerHour, int SearchesPerDay, int DownloadsPerDay)
{
    public const int Minimum = 1;

    public const int Maximum = 1_000_000;

    /// <summary>Whether every number is inside the range an administrator may set.</summary>
    public bool IsValid =>
        SearchesPerHour is >= Minimum and <= Maximum
        && SearchesPerDay is >= Minimum and <= Maximum
        && DownloadsPerDay is >= Minimum and <= Maximum;

    /// <summary>
    /// Half of each counter, never below one. The design's ramp applies to the counters it names,
    /// and a limit of zero would lock an account out of the product rather than slow it down.
    /// </summary>
    public PlanQuota Half() => new(HalfOf(SearchesPerHour), HalfOf(SearchesPerDay), HalfOf(DownloadsPerDay));

    private static int HalfOf(int value) => Math.Max(Minimum, value / 2);
}
