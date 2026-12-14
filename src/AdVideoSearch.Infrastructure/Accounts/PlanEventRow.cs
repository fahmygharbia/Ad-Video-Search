namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// One recorded change to a plan itself: which plan, what was done, by which administrator, when,
/// and which fields moved. A price or an allowance changing without a record of who changed it is
/// the thing an audit asks about first.
/// </summary>
public sealed class PlanEventRow
{
    public Guid Id { get; set; }

    /// <summary>
    /// The ledger's order. Two facts can share an instant, because the clock a test or a fast
    /// administrator moves does not advance between them, so the timestamp alone cannot say which
    /// came first. The database assigns this, and it only ever grows.
    /// </summary>
    public long Seq { get; set; }

    public Guid PlanId { get; set; }

    /// <summary>Created or Updated.</summary>
    public string Kind { get; set; } = string.Empty;

    public Guid? ActorAccountId { get; set; }

    public string ActorEmail { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>The changed fields as JSON, so the history says what moved rather than only that something did.</summary>
    public string Changes { get; set; } = "{}";
}
