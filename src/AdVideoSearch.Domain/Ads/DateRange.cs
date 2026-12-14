namespace AdVideoSearch.Domain.Ads;

/// <summary>
/// An inclusive run-date window. The ordering invariant lives here because every layer
/// above (validation, adapters, filters) assumes it.
/// </summary>
public readonly record struct DateRange
{
    public DateRange(DateOnly from, DateOnly to)
    {
        if (to < from)
        {
            throw new ArgumentOutOfRangeException(
                nameof(to),
                to,
                "The end of a date range cannot be before its start.");
        }

        From = from;
        To = to;
    }

    public DateOnly From { get; }

    public DateOnly To { get; }
}
