namespace AdVideoSearch.Application.Billing;

/// <summary>
/// What registration needs from the plan catalogue: put this new account on the free plan. It is a
/// port of its own so an account can be created without the whole catalogue being in scope.
/// </summary>
public interface IAccountPlanStarter
{
    Task<SubscriptionRecord?> StartFreeAsync(Guid accountId, DateTimeOffset now, CancellationToken ct);
}

/// <summary>
/// One subscription per account, and the ledger of every change made to it. The ledger is the
/// reason a payment provider can be added later without rewriting the history: an administrator's
/// change and a provider's change are the same kind of fact.
/// </summary>
public interface ISubscriptionStore
{
    Task<SubscriptionRecord?> FindByAccountAsync(Guid accountId, CancellationToken ct);

    Task<IReadOnlyDictionary<Guid, SubscriptionRecord>> ForAccountsAsync(IReadOnlyCollection<Guid> accountIds, CancellationToken ct);

    /// <summary>Writes the account's one subscription, replacing whatever it had.</summary>
    Task<SubscriptionRecord> SaveAsync(SubscriptionWrite write, CancellationToken ct);

    /// <summary>Writes the subscription only when the account has none, which is how registration starts one.</summary>
    Task<SubscriptionRecord?> EnsureAsync(SubscriptionWrite write, CancellationToken ct);

    Task AppendEventAsync(SubscriptionEventRecord record, CancellationToken ct);

    Task<IReadOnlyList<SubscriptionEventRecord>> EventsAsync(Guid accountId, int limit, CancellationToken ct);

    /// <summary>Gives every account without a subscription the plan named, and reports how many it gave.</summary>
    Task<int> BackfillAsync(Guid planId, DateTimeOffset now, CancellationToken ct);
}
