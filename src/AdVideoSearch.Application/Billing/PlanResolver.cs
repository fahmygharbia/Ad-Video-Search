using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Billing;

/// <summary>
/// The resolver the product runs on: the account's one subscription, the plan it names, and the
/// free plan behind both. Nothing is cached, on purpose: an administrator's edit has to change what
/// the gate enforces on the account's next request, not after a restart.
/// </summary>
public sealed class PlanResolver : IPlanResolver
{
    private readonly IPlanStore _plans;
    private readonly ISubscriptionStore _subscriptions;
    private readonly PlanCatalogSettings _settings;

    public PlanResolver(IPlanStore plans, ISubscriptionStore subscriptions, PlanCatalogSettings settings)
    {
        _plans = plans ?? throw new ArgumentNullException(nameof(plans));
        _subscriptions = subscriptions ?? throw new ArgumentNullException(nameof(subscriptions));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    public async Task<EffectivePlan> ResolveAsync(Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        var subscription = await _subscriptions.FindByAccountAsync(accountId, ct).ConfigureAwait(false);
        var free = await FreePlanAsync(ct).ConfigureAwait(false);

        if (subscription is null || subscription.Status is not SubscriptionStatus.Active)
        {
            return EffectivePlanRule.Resolve(subscription, free, _ => null, now);
        }

        var plan = await _plans.FindAsync(subscription.PlanId, ct).ConfigureAwait(false);

        return EffectivePlanRule.Resolve(subscription, free, _ => plan, now);
    }

    /// <summary>The free plan, which is the fallback for every account. Its absence is a broken catalogue.</summary>
    public async Task<PlanRecord> FreePlanAsync(CancellationToken ct) =>
        await _plans.FindByCodeAsync(_settings.FreePlanCode, ct).ConfigureAwait(false)
        ?? throw new InvalidOperationException(
            $"The plan catalogue has no '{_settings.FreePlanCode}' plan. The free plan is the fallback for every account and cannot be missing.");
}
