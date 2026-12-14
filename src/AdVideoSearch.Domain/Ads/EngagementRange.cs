namespace AdVideoSearch.Domain.Ads;

/// <summary>
/// The engagement a platform reports as a band rather than a number (design 4.2).
/// </summary>
public sealed record EngagementRange
{
    public EngagementRange(long lower, long upper)
    {
        if (lower < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(lower), lower, "Engagement cannot be negative.");
        }

        if (upper < lower)
        {
            throw new ArgumentOutOfRangeException(nameof(upper), upper, "The top of a range cannot be below its floor.");
        }

        Lower = lower;
        Upper = upper;
    }

    public long Lower { get; }

    public long Upper { get; }
}
