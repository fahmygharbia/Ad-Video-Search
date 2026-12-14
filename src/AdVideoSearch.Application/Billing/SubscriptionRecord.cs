using AdVideoSearch.Application.Common;
using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Billing;

/// <summary>
/// One account's subscription: which plan, where it stands, and the period it covers. An account
/// has at most one, which is what makes "the plan the quota gate reads" a single lookup rather than
/// a rule about precedence.
/// </summary>
public sealed record SubscriptionRecord(
    Guid Id,
    Guid AccountId,
    Guid PlanId,
    string PlanCode,
    SubscriptionStatus Status,
    DateTimeOffset PeriodStart,
    DateTimeOffset? PeriodEnd,
    string? ExternalReference,
    string? Note,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    /// <summary>Whether this subscription's period covers <paramref name="now"/>, with no end meaning it never runs out.</summary>
    public bool Covers(DateTimeOffset now) =>
        Status is SubscriptionStatus.Active
        && PeriodStart <= now
        && (PeriodEnd is not { } end || now < end);
}

/// <summary>One recorded subscription fact: the change, who made it, from where, and when.</summary>
public sealed record SubscriptionEventRecord(
    Guid Id,
    Guid AccountId,
    SubscriptionEventKind Kind,
    string? FromPlanCode,
    string? ToPlanCode,
    Guid? ActorAccountId,
    string ActorEmail,
    PlanChangeSource Source,
    DateTimeOffset OccurredAt,
    string? Note,
    string? ExternalReference);

/// <summary>
/// The subscription as the account and the admin surface read it: the plan in force, the row behind
/// it, and whether the account is on the fallback rather than on a plan it was given.
/// </summary>
public sealed record SubscriptionView(
    PlanRecord Plan,
    SubscriptionRecord? Subscription,
    bool IsFallback,
    string? FallbackReason,
    DateTimeOffset AsOf);

/// <summary>A subscription write, which is the whole row: one per account, so a write replaces it.</summary>
public sealed record SubscriptionWrite(
    Guid AccountId,
    Guid PlanId,
    SubscriptionStatus Status,
    DateTimeOffset PeriodStart,
    DateTimeOffset? PeriodEnd,
    string? ExternalReference,
    string? Note,
    DateTimeOffset UpdatedAt);

/// <summary>A subscription change, or the reason it was refused.</summary>
public sealed record SubscriptionOutcome(SubscriptionRecord? Subscription, Refusal? Refusal)
{
    public static SubscriptionOutcome Ok(SubscriptionRecord subscription) => new(subscription, null);

    public static SubscriptionOutcome Refused(Refusal refusal) => new(null, refusal);
}

/// <summary>
/// What a payment provider reports later: the account, the plan it bought, the period it bought and
/// the provider's own reference. It is a fact to record, not an instruction to charge anything.
/// </summary>
public sealed record ProviderSubscriptionChange(
    Guid AccountId,
    string PlanCode,
    SubscriptionStatus Status,
    DateTimeOffset PeriodStart,
    DateTimeOffset? PeriodEnd,
    string ExternalReference,
    string? Note);

/// <summary>
/// The seam a payment provider plugs into. Applying one of these records exactly what an
/// administrator's change records, with <see cref="PlanChangeSource.PaymentProvider"/> as the
/// source, so adding a provider is a new caller rather than a new history.
/// </summary>
public interface ISubscriptionChangeSink
{
    Task<SubscriptionOutcome> ApplyAsync(ProviderSubscriptionChange change, CancellationToken ct);
}
