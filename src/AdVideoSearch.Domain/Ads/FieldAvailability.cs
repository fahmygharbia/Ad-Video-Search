namespace AdVideoSearch.Domain.Ads;

/// <summary>How reliably a source fills one field (design 4.3).</summary>
public enum FieldAvailability
{
    /// <summary>The adapter returns a value for this field on every record.</summary>
    Present = 1,

    /// <summary>The field is filled on some records and null on others.</summary>
    Sometimes = 2,

    /// <summary>The source has no such field. A null here is the truth, not a parse failure.</summary>
    NotAvailable = 3,
}
