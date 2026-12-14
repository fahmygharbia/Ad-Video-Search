using AdVideoSearch.Application.Common;
using AdVideoSearch.Domain.Billing;
using System.Globalization;
using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Billing;

/// <summary>One account as the admin surface sees it: the plan it is on, what that grants, and what it has used.</summary>
public sealed record AccountPlanOverview(
    AccountRecord Account,
    PlanRecord Plan,
    SubscriptionRecord? Subscription,
    bool IsFallback,
    string? FallbackReason,
    UsageSnapshot Usage,
    QuotaLimits Limits);

/// <summary>
/// The plan catalogue and the subscriptions built on it: creating and editing plans, putting an
/// account on one, ending one, and reading what an account is held to. Everything an administrator
/// does lands as a fact with who did it and when, which is the seam a payment provider plugs into
/// later.
/// </summary>
public sealed class PlanService : ISubscriptionChangeSink, IAccountPlanStarter
{
    private const int MaximumPrice = 1_000_000;

    private readonly IPlanStore _plans;
    private readonly ISubscriptionStore _subscriptions;
    private readonly IAccountStore _accounts;
    private readonly IPlanResolver _resolver;
    private readonly PlanCatalogSettings _settings;
    private readonly QuotaOptions _quotaOptions;
    private readonly IUsageLedger _usage;
    private readonly TimeProvider _clock;

    public PlanService(
        IPlanStore plans,
        ISubscriptionStore subscriptions,
        IAccountStore accounts,
        IPlanResolver resolver,
        PlanCatalogSettings settings,
        QuotaOptions quotaOptions,
        IUsageLedger usage,
        TimeProvider clock)
    {
        _plans = plans ?? throw new ArgumentNullException(nameof(plans));
        _subscriptions = subscriptions ?? throw new ArgumentNullException(nameof(subscriptions));
        _accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _quotaOptions = quotaOptions ?? throw new ArgumentNullException(nameof(quotaOptions));
        _usage = usage ?? throw new ArgumentNullException(nameof(usage));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public PlanCatalogSettings Settings => _settings;

    // ---- the catalogue -------------------------------------------------------------------------

    public Task<IReadOnlyList<PlanRecord>> ListAsync(bool includeInactive, CancellationToken ct) =>
        _plans.ListAsync(includeInactive, ct);

    public Task<PlanRecord?> FindAsync(Guid planId, CancellationToken ct) => _plans.FindAsync(planId, ct);

    public Task<IReadOnlyList<PlanEventRecord>> PlanEventsAsync(Guid planId, int limit, CancellationToken ct) =>
        _plans.EventsAsync(planId, limit, ct);

    public async Task<PlanOutcome> CreateAsync(PlanDraft draft, AccountContext actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);

        var normalized = draft with { Code = NormalizeCode(draft.Code), Translations = Normalize(draft.Translations) };

        if (await ValidateAsync(normalized, existing: null, ct).ConfigureAwait(false) is { } refusal)
        {
            return PlanOutcome.Refused(refusal);
        }

        var plan = await _plans.AddAsync(normalized, ct).ConfigureAwait(false);

        await RecordPlanEventAsync(plan, "Created", actor, Describe(null, plan), ct).ConfigureAwait(false);

        return PlanOutcome.Ok(plan);
    }

    public async Task<PlanOutcome> UpdateAsync(Guid planId, PlanDraft draft, AccountContext actor, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(actor);

        var existing = await _plans.FindAsync(planId, ct).ConfigureAwait(false);

        if (existing is null)
        {
            return PlanOutcome.Refused(Refusal.Of(
                ErrorCodes.PlanNotFound,
                "No plan has that id.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["planId"] = planId }));
        }

        // The code is the stable machine key a client may hold, so an edit cannot move it.
        if (!string.Equals(existing.Code, NormalizeCode(draft.Code), StringComparison.Ordinal))
        {
            return PlanOutcome.Refused(Refusal.Of(
                ErrorCodes.PlanCodeImmutable,
                "A plan's code cannot change once the plan exists.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = existing.Code }));
        }

        var normalized = draft with { Code = existing.Code, Translations = Normalize(draft.Translations) };

        if (await ValidateAsync(normalized, existing, ct).ConfigureAwait(false) is { } refusal)
        {
            return PlanOutcome.Refused(refusal);
        }

        // The free plan is the fallback every account without a paid plan resolves to, so it cannot
        // be switched off, and it cannot stop being free.
        if (string.Equals(existing.Code, _settings.FreePlanCode, StringComparison.Ordinal))
        {
            if (!normalized.IsActive)
            {
                return PlanOutcome.Refused(Refusal.Of(
                    ErrorCodes.PlanFreePlanRequired,
                    "The free plan is the fallback for every account, so it cannot be deactivated.",
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = existing.Code }));
            }

            if (normalized.PriceAmount != 0m)
            {
                return PlanOutcome.Refused(Refusal.Of(
                    ErrorCodes.PlanFreePlanPriced,
                    "The free plan is the fallback for every account, so it cannot be given a price.",
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = existing.Code }));
            }
        }

        var updated = await _plans.UpdateAsync(planId, normalized, ct).ConfigureAwait(false);

        if (updated is null)
        {
            return PlanOutcome.Refused(Refusal.Of(
                ErrorCodes.PlanNotFound,
                "No plan has that id.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["planId"] = planId }));
        }

        await RecordPlanEventAsync(updated, "Updated", actor, Describe(existing, updated), ct).ConfigureAwait(false);

        return PlanOutcome.Ok(updated);
    }

    // ---- subscriptions -------------------------------------------------------------------------

    /// <summary>Starts an account on the free plan, which is what registration does and what a backfill does.</summary>
    public async Task<SubscriptionRecord?> StartFreeAsync(Guid accountId, DateTimeOffset now, CancellationToken ct)
    {
        var free = await FreePlanAsync(ct).ConfigureAwait(false);

        var created = await _subscriptions
            .EnsureAsync(new SubscriptionWrite(accountId, free.Id, SubscriptionStatus.Active, now, null, null, null, now), ct)
            .ConfigureAwait(false);

        if (created is not null)
        {
            await AppendEventAsync(accountId, SubscriptionEventKind.PlanAssigned, null, free.Code, null, "system", PlanChangeSource.System, now, "Registration", null, ct)
                .ConfigureAwait(false);
        }

        return created;
    }

    /// <summary>Gives every account without a subscription the free plan, which is what a database from before plans needs.</summary>
    public async Task<int> BackfillFreeAsync(CancellationToken ct)
    {
        var free = await FreePlanAsync(ct).ConfigureAwait(false);
        var now = _clock.GetUtcNow();
        // A backfill gives each account its own row and its own PlanAssigned event, written by the
        // store in one statement per account; there is no ledger row for "the backfill" itself.
        return await _subscriptions.BackfillAsync(free.Id, now, ct).ConfigureAwait(false);
    }

    /// <summary>Puts an account on a plan. A paid plan with no end gets one interval, so a period is never open-ended.</summary>
    public async Task<SubscriptionOutcome> AssignAsync(
        AccountContext actor,
        Guid accountId,
        string planCode,
        DateTimeOffset? periodStart,
        DateTimeOffset? periodEnd,
        string? note,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var code = NormalizeCode(planCode);
        var plan = await _plans.FindByCodeAsync(code, ct).ConfigureAwait(false);

        if (plan is null)
        {
            return SubscriptionOutcome.Refused(Refusal.Of(
                ErrorCodes.PlanNotFound,
                "No plan has that code.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = code }));
        }

        if (!plan.IsActive)
        {
            return SubscriptionOutcome.Refused(Refusal.Of(
                ErrorCodes.SubscriptionPlanInactive,
                "That plan is not active, so it cannot be assigned.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = plan.Code }));
        }

        if (await _accounts.FindAsync(accountId, ct).ConfigureAwait(false) is null)
        {
            return SubscriptionOutcome.Refused(Refusal.Of(
                ErrorCodes.AccountNotFound,
                "No account has that id.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["accountId"] = accountId }));
        }

        var now = _clock.GetUtcNow();
        var start = periodStart ?? now;
        DateTimeOffset? end = plan.IsFree ? null : periodEnd ?? AddInterval(start, plan.Interval);

        if (end is { } candidate && candidate <= start)
        {
            return SubscriptionOutcome.Refused(Refusal.Of(
                ErrorCodes.SubscriptionInvalidPeriod,
                "The period has to end after it starts.",
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["periodStart"] = start,
                    ["periodEnd"] = candidate,
                }));
        }

        var existing = await _subscriptions.FindByAccountAsync(accountId, ct).ConfigureAwait(false);

        var saved = await _subscriptions
            .SaveAsync(new SubscriptionWrite(accountId, plan.Id, SubscriptionStatus.Active, start, end, null, note, now), ct)
            .ConfigureAwait(false);

        var kind = existing is null
            ? SubscriptionEventKind.PlanAssigned
            : existing.PlanId == plan.Id ? SubscriptionEventKind.Renewed : SubscriptionEventKind.PlanChanged;

        await AppendEventAsync(accountId, kind, existing?.PlanCode, plan.Code, actor.Id, actor.Email, PlanChangeSource.Admin, now, note, null, ct)
            .ConfigureAwait(false);

        return SubscriptionOutcome.Ok(saved);
    }

    /// <summary>Ends a subscription now. The account keeps working on the free plan.</summary>
    public async Task<SubscriptionOutcome> CancelAsync(AccountContext actor, Guid accountId, string? note, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var existing = await _subscriptions.FindByAccountAsync(accountId, ct).ConfigureAwait(false);

        if (existing is null)
        {
            return SubscriptionOutcome.Refused(Refusal.Of(
                ErrorCodes.SubscriptionNotFound,
                "That account has no subscription to cancel.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["accountId"] = accountId }));
        }

        if (existing.Status is SubscriptionStatus.Cancelled)
        {
            return SubscriptionOutcome.Ok(existing);
        }

        var now = _clock.GetUtcNow();
        var free = await FreePlanAsync(ct).ConfigureAwait(false);

        var saved = await _subscriptions
            .SaveAsync(
                new SubscriptionWrite(
                    accountId,
                    free.Id,
                    SubscriptionStatus.Cancelled,
                    existing.PeriodStart,
                    now,
                    existing.ExternalReference,
                    note,
                    now),
                ct)
            .ConfigureAwait(false);

        await AppendEventAsync(accountId, SubscriptionEventKind.Cancelled, existing.PlanCode, free.Code, actor.Id, actor.Email, PlanChangeSource.Admin, now, note, null, ct)
            .ConfigureAwait(false);

        return SubscriptionOutcome.Ok(saved);
    }

    /// <summary>
    /// A payment provider's report, recorded exactly as an administrator's change is. Nothing calls
    /// this yet: it is the seam, and a test drives it to prove the history stays one history.
    /// </summary>
    public async Task<SubscriptionOutcome> ApplyAsync(ProviderSubscriptionChange change, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(change);

        var plan = await _plans.FindByCodeAsync(NormalizeCode(change.PlanCode), ct).ConfigureAwait(false);

        if (plan is null)
        {
            return SubscriptionOutcome.Refused(Refusal.Of(
                ErrorCodes.PlanNotFound,
                "No plan has that code.",
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = change.PlanCode }));
        }

        var now = _clock.GetUtcNow();
        var existing = await _subscriptions.FindByAccountAsync(change.AccountId, ct).ConfigureAwait(false);

        var saved = await _subscriptions
            .SaveAsync(
                new SubscriptionWrite(
                    change.AccountId,
                    plan.Id,
                    change.Status,
                    change.PeriodStart,
                    change.PeriodEnd,
                    change.ExternalReference,
                    change.Note,
                    now),
                ct)
            .ConfigureAwait(false);

        var kind = change.Status switch
        {
            SubscriptionStatus.Cancelled => SubscriptionEventKind.Cancelled,
            SubscriptionStatus.Lapsed => SubscriptionEventKind.Lapsed,
            _ => existing is null
                ? SubscriptionEventKind.PlanAssigned
                : existing.PlanId == plan.Id ? SubscriptionEventKind.Renewed : SubscriptionEventKind.PlanChanged,
        };

        await AppendEventAsync(
            change.AccountId,
            kind,
            existing?.PlanCode,
            plan.Code,
            null,
            "payment-provider",
            PlanChangeSource.PaymentProvider,
            now,
            change.Note,
            change.ExternalReference,
            ct).ConfigureAwait(false);

        return SubscriptionOutcome.Ok(saved);
    }

    /// <summary>
    /// The account's subscription as a screen reads it, observing a lapse on the way: a period that
    /// ran out is recorded as a fact once, not recomputed on every read.
    /// </summary>
    public async Task<SubscriptionView> SubscriptionForAsync(Guid accountId, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var subscription = await _subscriptions.FindByAccountAsync(accountId, ct).ConfigureAwait(false);

        if (subscription is { Status: SubscriptionStatus.Active, PeriodEnd: { } end } && end <= now)
        {
            subscription = await _subscriptions
                .SaveAsync(
                    new SubscriptionWrite(
                        accountId,
                        subscription.PlanId,
                        SubscriptionStatus.Lapsed,
                        subscription.PeriodStart,
                        subscription.PeriodEnd,
                        subscription.ExternalReference,
                        subscription.Note,
                        now),
                    ct)
                .ConfigureAwait(false);

            await AppendEventAsync(accountId, SubscriptionEventKind.Lapsed, subscription.PlanCode, subscription.PlanCode, null, "system", PlanChangeSource.System, now, "The period ended.", null, ct)
                .ConfigureAwait(false);
        }

        var effective = await _resolver.ResolveAsync(accountId, now, ct).ConfigureAwait(false);

        return new SubscriptionView(effective.Plan, subscription, effective.IsFallback, effective.FallbackReason, now);
    }

    public Task<IReadOnlyList<SubscriptionEventRecord>> SubscriptionEventsAsync(Guid accountId, int limit, CancellationToken ct) =>
        _subscriptions.EventsAsync(accountId, limit, ct);

    /// <summary>Every account with the plan it is on and what it has used, which is the admin list.</summary>
    public async Task<IReadOnlyList<AccountPlanOverview>> OverviewAsync(int limit, CancellationToken ct)
    {
        var accounts = await _accounts.ListAsync(limit, ct).ConfigureAwait(false);

        if (accounts.Count == 0)
        {
            return [];
        }

        var plans = (await _plans.ListAsync(includeInactive: true, ct).ConfigureAwait(false))
            .ToDictionary(plan => plan.Id);

        var free = plans.Values.FirstOrDefault(plan => string.Equals(plan.Code, _settings.FreePlanCode, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"The plan catalogue has no '{_settings.FreePlanCode}' plan.");

        var subscriptions = await _subscriptions
            .ForAccountsAsync(accounts.Select(account => account.Id).ToArray(), ct)
            .ConfigureAwait(false);

        var now = _clock.GetUtcNow();
        var overview = new List<AccountPlanOverview>(accounts.Count);

        foreach (var account in accounts)
        {
            subscriptions.TryGetValue(account.Id, out var subscription);

            var effective = EffectivePlanRule.Resolve(subscription, free, id => plans.GetValueOrDefault(id), now);
            var limits = QuotaPolicy.Limits(effective, now - account.CreatedAt, _quotaOptions);
            var usage = await _usage.ReadAsync(account.Id, now, ct).ConfigureAwait(false);

            overview.Add(new AccountPlanOverview(account, effective.Plan, subscription, effective.IsFallback, effective.FallbackReason, usage, limits));
        }

        return overview;
    }

    /// <summary>The plan the quota gate reads for one account, which the account page also shows.</summary>
    public Task<EffectivePlan> EffectiveAsync(Guid accountId, CancellationToken ct) =>
        _resolver.ResolveAsync(accountId, _clock.GetUtcNow(), ct);

    public async Task<PlanRecord> FreePlanAsync(CancellationToken ct) =>
        await _plans.FindByCodeAsync(_settings.FreePlanCode, ct).ConfigureAwait(false)
        ?? throw new InvalidOperationException(
            $"The plan catalogue has no '{_settings.FreePlanCode}' plan. The free plan is the fallback for every account and cannot be missing.");

    // ---- validation ----------------------------------------------------------------------------

    private async Task<Refusal?> ValidateAsync(PlanDraft draft, PlanRecord? existing, CancellationToken ct)
    {
        if (existing is null)
        {
            if (!IsValidCode(draft.Code))
            {
                return Invalid("code", "shape", new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = draft.Code });
            }

            if (await _plans.FindByCodeAsync(draft.Code, ct).ConfigureAwait(false) is not null)
            {
                return Refusal.Of(
                    ErrorCodes.PlanCodeTaken,
                    "Another plan already uses that code.",
                    new Dictionary<string, object?>(StringComparer.Ordinal) { ["code"] = draft.Code });
            }
        }

        if (draft.PriceAmount < 0m || draft.PriceAmount > MaximumPrice)
        {
            return Invalid("price", "out_of_range", new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["price"] = draft.PriceAmount,
                ["maximum"] = MaximumPrice,
            });
        }

        if (!IsCurrency(draft.Currency))
        {
            return Invalid("currency", "shape", new Dictionary<string, object?>(StringComparer.Ordinal) { ["currency"] = draft.Currency });
        }

        if (!Enum.IsDefined(draft.Interval))
        {
            return Invalid("interval", "unsupported", new Dictionary<string, object?>(StringComparer.Ordinal) { ["interval"] = draft.Interval.ToString() });
        }

        if (!draft.Quota.IsValid)
        {
            return Invalid("quota", "out_of_range", new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["searchesPerHour"] = draft.Quota.SearchesPerHour,
                ["searchesPerDay"] = draft.Quota.SearchesPerDay,
                ["downloadsPerDay"] = draft.Quota.DownloadsPerDay,
                ["minimum"] = PlanQuota.Minimum,
                ["maximum"] = PlanQuota.Maximum,
            });
        }

        if (draft.Quota.SearchesPerHour > draft.Quota.SearchesPerDay)
        {
            return Invalid("searchesPerHour", "above_day", new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["searchesPerHour"] = draft.Quota.SearchesPerHour,
                ["searchesPerDay"] = draft.Quota.SearchesPerDay,
            });
        }

        if (draft.Translations.Count == 0)
        {
            return Invalid("translations", "required", new Dictionary<string, object?>(StringComparer.Ordinal));
        }

        var duplicated = draft.Translations
            .GroupBy(translation => translation.Language, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);

        if (duplicated is not null)
        {
            return Invalid("translations", "duplicate_language", new Dictionary<string, object?>(StringComparer.Ordinal) { ["language"] = duplicated.Key });
        }

        foreach (var translation in draft.Translations)
        {
            if (!_settings.SupportedLanguages.Contains(translation.Language, StringComparer.Ordinal))
            {
                return Invalid("language", "unsupported", new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["language"] = translation.Language,
                    ["supported"] = _settings.SupportedLanguages,
                });
            }

            if (string.IsNullOrWhiteSpace(translation.Name) || translation.Name.Length > 120)
            {
                return Invalid("translations.name", "shape", new Dictionary<string, object?>(StringComparer.Ordinal) { ["language"] = translation.Language });
            }

            if (translation.Description.Length > 500)
            {
                return Invalid("translations.description", "shape", new Dictionary<string, object?>(StringComparer.Ordinal) { ["language"] = translation.Language });
            }
        }

        if (draft.Translations.All(translation => !string.Equals(translation.Language, _settings.DefaultLanguage, StringComparison.Ordinal)))
        {
            return Invalid("translations", "missing_default_language", new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["language"] = _settings.DefaultLanguage,
            });
        }

        return null;
    }

    private static Refusal Invalid(string field, string reason, Dictionary<string, object?> values)
    {
        values["field"] = field;
        values["reason"] = reason;

        return Refusal.Of(ErrorCodes.PlanInvalid, $"The plan's {field} was refused ({reason}).", values);
    }

    // ---- recording -----------------------------------------------------------------------------

    private async Task RecordPlanEventAsync(PlanRecord plan, string kind, AccountContext actor, IReadOnlyDictionary<string, string> changes, CancellationToken ct) =>
        await _plans
            .AppendEventAsync(
                new PlanEventRecord(Guid.NewGuid(), plan.Id, kind, actor.Id, actor.Email, _clock.GetUtcNow(), changes),
                ct)
            .ConfigureAwait(false);

    private async Task AppendEventAsync(
        Guid accountId,
        SubscriptionEventKind kind,
        string? fromPlanCode,
        string? toPlanCode,
        Guid? actorAccountId,
        string actorEmail,
        PlanChangeSource source,
        DateTimeOffset occurredAt,
        string? note,
        string? externalReference,
        CancellationToken ct) =>
        await _subscriptions
            .AppendEventAsync(
                new SubscriptionEventRecord(
                    Guid.NewGuid(),
                    accountId,
                    kind,
                    fromPlanCode,
                    toPlanCode,
                    actorAccountId,
                    actorEmail,
                    source,
                    occurredAt,
                    note,
                    externalReference),
                ct)
            .ConfigureAwait(false);

    private static IReadOnlyDictionary<string, string> Describe(PlanRecord? before, PlanRecord after)
    {
        var changes = new Dictionary<string, string>(StringComparer.Ordinal);

        if (before is null)
        {
            changes["price"] = after.PriceAmount.ToString(CultureInfo.InvariantCulture);
            changes["currency"] = after.Currency;
            changes["interval"] = after.Interval.ToString();
            changes["searchesPerHour"] = after.Quota.SearchesPerHour.ToString(CultureInfo.InvariantCulture);
            changes["searchesPerDay"] = after.Quota.SearchesPerDay.ToString(CultureInfo.InvariantCulture);
            changes["downloadsPerDay"] = after.Quota.DownloadsPerDay.ToString(CultureInfo.InvariantCulture);
            changes["order"] = after.Order.ToString(CultureInfo.InvariantCulture);
            changes["active"] = after.IsActive.ToString();

            return changes;
        }

        Add(changes, "price", before.PriceAmount.ToString(CultureInfo.InvariantCulture), after.PriceAmount.ToString(CultureInfo.InvariantCulture));
        Add(changes, "currency", before.Currency, after.Currency);
        Add(changes, "interval", before.Interval.ToString(), after.Interval.ToString());
        Add(changes, "searchesPerHour", before.Quota.SearchesPerHour.ToString(CultureInfo.InvariantCulture), after.Quota.SearchesPerHour.ToString(CultureInfo.InvariantCulture));
        Add(changes, "searchesPerDay", before.Quota.SearchesPerDay.ToString(CultureInfo.InvariantCulture), after.Quota.SearchesPerDay.ToString(CultureInfo.InvariantCulture));
        Add(changes, "downloadsPerDay", before.Quota.DownloadsPerDay.ToString(CultureInfo.InvariantCulture), after.Quota.DownloadsPerDay.ToString(CultureInfo.InvariantCulture));
        Add(changes, "order", before.Order.ToString(CultureInfo.InvariantCulture), after.Order.ToString(CultureInfo.InvariantCulture));
        Add(changes, "active", before.IsActive.ToString(), after.IsActive.ToString());

        foreach (var translation in after.Translations)
        {
            var previous = before.Translation(translation.Language);

            Add(
                changes,
                $"name.{translation.Language}",
                previous?.Name ?? string.Empty,
                translation.Name);
            Add(
                changes,
                $"description.{translation.Language}",
                previous?.Description ?? string.Empty,
                translation.Description);
        }

        return changes;
    }

    private static void Add(Dictionary<string, string> changes, string field, string before, string after)
    {
        if (!string.Equals(before, after, StringComparison.Ordinal))
        {
            changes[field] = $"{before} -> {after}";
        }
    }

    private static DateTimeOffset AddInterval(DateTimeOffset start, PlanInterval interval) =>
        interval is PlanInterval.Year ? start.AddYears(1) : start.AddMonths(1);

    private static string NormalizeCode(string? code) => (code ?? string.Empty).Trim().ToLowerInvariant();

    private static IReadOnlyList<PlanTranslation> Normalize(IReadOnlyList<PlanTranslation>? translations) =>
        (translations ?? [])
            .Select(translation => new PlanTranslation(
                (translation.Language ?? string.Empty).Trim().ToLowerInvariant(),
                (translation.Name ?? string.Empty).Trim(),
                (translation.Description ?? string.Empty).Trim()))
            .ToArray();

    private static bool IsValidCode(string code) =>
        code.Length is >= 2 and <= 32
        && code[0] is >= 'a' and <= 'z'
        && code.All(character => character is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')
        && !code.Contains("--", StringComparison.Ordinal)
        && !code.EndsWith("-", StringComparison.Ordinal);

    private static bool IsCurrency(string? currency) =>
        currency is { Length: 3 }
        && currency.All(character => character is >= 'A' and <= 'Z');
}
