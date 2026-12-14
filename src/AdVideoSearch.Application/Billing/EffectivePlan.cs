using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Billing;

/// <summary>
/// The plan an account is held to right now, and whether that is the plan it was given or the free
/// fallback. Every enforcement point and every screen reads this, so what a user is shown and what
/// the server enforces come from the same decision.
/// </summary>
public sealed record EffectivePlan(PlanRecord Plan, SubscriptionRecord? Subscription, bool IsFallback, string? FallbackReason);

/// <summary>
/// The one statement of what happens when a subscription ends: the account falls back to the free
/// plan rather than being locked out. A lapsed subscription, a cancelled one, one that has not
/// started yet and an account with no subscription at all all resolve the same way, and the reason
/// is carried so a screen can say which it was.
/// </summary>
public static class EffectivePlanRule
{
    public const string NoSubscription = "no_subscription";

    public const string Cancelled = "cancelled";

    public const string Lapsed = "lapsed";

    public const string NotStarted = "not_started";

    /// <summary>
    /// Resolves the plan in force. A subscription whose plan row is gone also falls back, because an
    /// account must never be left with no allowance at all.
    /// </summary>
    public static EffectivePlan Resolve(
        SubscriptionRecord? subscription,
        PlanRecord freePlan,
        Func<Guid, PlanRecord?> planById,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(freePlan);
        ArgumentNullException.ThrowIfNull(planById);

        if (subscription is null)
        {
            return new EffectivePlan(freePlan, null, true, NoSubscription);
        }

        if (subscription.Status is SubscriptionStatus.Cancelled)
        {
            return new EffectivePlan(freePlan, subscription, true, Cancelled);
        }

        if (subscription.Status is SubscriptionStatus.Lapsed)
        {
            return new EffectivePlan(freePlan, subscription, true, Lapsed);
        }

        if (subscription.PeriodStart > now)
        {
            return new EffectivePlan(freePlan, subscription, true, NotStarted);
        }

        if (subscription.PeriodEnd is { } end && now >= end)
        {
            return new EffectivePlan(freePlan, subscription, true, Lapsed);
        }

        var plan = planById(subscription.PlanId);

        return plan is null
            ? new EffectivePlan(freePlan, subscription, true, NoSubscription)
            : new EffectivePlan(plan, subscription, IsFallback: false, FallbackReason: null);
    }
}
