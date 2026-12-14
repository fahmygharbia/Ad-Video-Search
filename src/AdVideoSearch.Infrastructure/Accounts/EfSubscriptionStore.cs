using AdVideoSearch.Application.Billing;
using AdVideoSearch.Domain.Billing;
using AdVideoSearch.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// One subscription per account and the append-only ledger beside it. The unique index on
/// <c>account_id</c> is what makes "one plan per account" true under two administrators clicking at
/// once, rather than a rule the application hopes it enforced.
/// </summary>
public sealed class EfSubscriptionStore : ISubscriptionStore
{
    private readonly AccountsDbContext _db;

    public EfSubscriptionStore(AccountsDbContext db) => _db = db ?? throw new ArgumentNullException(nameof(db));

    public async Task<SubscriptionRecord?> FindByAccountAsync(Guid accountId, CancellationToken ct)
    {
        var row = await _db.Subscriptions
            .AsNoTracking()
            .Include(subscription => subscription.Plan)
            .FirstOrDefaultAsync(subscription => subscription.AccountId == accountId, ct)
            .ConfigureAwait(false);

        return row is null ? null : ToRecord(row, row.Plan?.Code ?? string.Empty);
    }

    public async Task<IReadOnlyDictionary<Guid, SubscriptionRecord>> ForAccountsAsync(
        IReadOnlyCollection<Guid> accountIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(accountIds);

        if (accountIds.Count == 0)
        {
            return new Dictionary<Guid, SubscriptionRecord>();
        }

        var rows = await _db.Subscriptions
            .AsNoTracking()
            .Include(subscription => subscription.Plan)
            .Where(subscription => accountIds.Contains(subscription.AccountId))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows.ToDictionary(row => row.AccountId, row => ToRecord(row, row.Plan?.Code ?? string.Empty));
    }

    public async Task<SubscriptionRecord> SaveAsync(SubscriptionWrite write, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(write);

        var row = await _db.Subscriptions
            .Include(subscription => subscription.Plan)
            .FirstOrDefaultAsync(subscription => subscription.AccountId == write.AccountId, ct)
            .ConfigureAwait(false);

        if (row is null)
        {
            row = new SubscriptionRow
            {
                Id = Guid.NewGuid(),
                AccountId = write.AccountId,
                CreatedAt = write.UpdatedAt,
            };

            _db.Subscriptions.Add(row);
        }

        row.PlanId = write.PlanId;
        row.Status = write.Status;
        row.PeriodStart = write.PeriodStart;
        row.PeriodEnd = write.PeriodEnd;
        row.ExternalReference = write.ExternalReference;
        row.Note = write.Note;
        row.UpdatedAt = write.UpdatedAt;

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        // The plan's code travels with the subscription so a caller never has to join to say which
        // plan it was, and so the ledger's from/to codes are the same vocabulary. It is read as a
        // projection rather than through the navigation: the navigation still points at the plan the
        // subscription had before this write.
        var planCode = await _db.Plans
            .AsNoTracking()
            .Where(plan => plan.Id == row.PlanId)
            .Select(plan => plan.Code)
            .FirstAsync(ct)
            .ConfigureAwait(false);

        return ToRecord(row, planCode);
    }

    public async Task<SubscriptionRecord?> EnsureAsync(SubscriptionWrite write, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(write);

        var exists = await _db.Subscriptions
            .AsNoTracking()
            .AnyAsync(subscription => subscription.AccountId == write.AccountId, ct)
            .ConfigureAwait(false);

        return exists ? null : await SaveAsync(write, ct).ConfigureAwait(false);
    }

    public async Task AppendEventAsync(SubscriptionEventRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);

        _db.SubscriptionEvents.Add(new SubscriptionEventRow
        {
            Id = record.Id == Guid.Empty ? Guid.NewGuid() : record.Id,
            AccountId = record.AccountId,
            Kind = record.Kind,
            FromPlanCode = record.FromPlanCode,
            ToPlanCode = record.ToPlanCode,
            ActorAccountId = record.ActorAccountId,
            ActorEmail = record.ActorEmail,
            Source = record.Source,
            OccurredAt = record.OccurredAt,
            Note = record.Note,
            ExternalReference = record.ExternalReference,
        });

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SubscriptionEventRecord>> EventsAsync(Guid accountId, int limit, CancellationToken ct)
    {
        var rows = await _db.SubscriptionEvents
            .AsNoTracking()
            .Where(row => row.AccountId == accountId)
            .OrderByDescending(row => row.OccurredAt)
            .ThenByDescending(row => row.Seq)
            .Take(Math.Clamp(limit, 1, 200))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows
            .Select(row => new SubscriptionEventRecord(
                row.Id,
                row.AccountId,
                row.Kind,
                row.FromPlanCode,
                row.ToPlanCode,
                row.ActorAccountId,
                row.ActorEmail,
                row.Source,
                row.OccurredAt,
                row.Note,
                row.ExternalReference))
            .ToArray();
    }

    public async Task<int> BackfillAsync(Guid planId, DateTimeOffset now, CancellationToken ct)
    {
        // An account created before plans existed has no subscription. This brings those accounts
        // forward, and writes the same ledger fact for each one that any other plan change writes.
        //
        // It is LINQ rather than one statement because the set-based version needed RETURNING, which
        // only one of the two engines has, and because a backfill runs once against a small set: one
        // row per account that predates plans. Both engines therefore run this same code.
        var planCode = await _db.Plans
            .Where(plan => plan.Id == planId)
            .Select(plan => plan.Code)
            .FirstAsync(ct)
            .ConfigureAwait(false);

        var orphans = await _db.Users
            .Where(user => !_db.Subscriptions.Any(subscription => subscription.AccountId == user.Id))
            .Select(user => new { user.Id, user.CreatedAt })
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (orphans.Count == 0)
        {
            return 0;
        }

        foreach (var account in orphans)
        {
            _db.Subscriptions.Add(new SubscriptionRow
            {
                Id = Guid.NewGuid(),
                AccountId = account.Id,
                PlanId = planId,
                Status = SubscriptionStatus.Active,
                PeriodStart = account.CreatedAt,
                PeriodEnd = null,
                CreatedAt = now,
                UpdatedAt = now,
            });

            _db.SubscriptionEvents.Add(new SubscriptionEventRow
            {
                Id = Guid.NewGuid(),
                AccountId = account.Id,
                Kind = SubscriptionEventKind.PlanAssigned,
                FromPlanCode = null,
                ToPlanCode = planCode,
                ActorAccountId = null,
                ActorEmail = "system",
                Source = PlanChangeSource.System,
                OccurredAt = now,
                Note = "Backfilled at startup",
            });
        }

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        return orphans.Count;
    }

    private static SubscriptionRecord ToRecord(SubscriptionRow row, string planCode) =>
        new(
            row.Id,
            row.AccountId,
            row.PlanId,
            planCode,
            row.Status,
            row.PeriodStart,
            row.PeriodEnd,
            row.ExternalReference,
            row.Note,
            row.CreatedAt,
            row.UpdatedAt);
}
