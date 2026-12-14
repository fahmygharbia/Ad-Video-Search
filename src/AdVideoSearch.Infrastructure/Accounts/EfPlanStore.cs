using AdVideoSearch.Domain.Billing;
using System.Text.Json;
using AdVideoSearch.Application.Billing;
using AdVideoSearch.Domain;
using Microsoft.EntityFrameworkCore;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// The plan catalogue in Postgres. Every read is a real read: nothing here caches a plan, because an
/// administrator's edit has to reach the quota gate on the account's next request.
/// </summary>
public sealed class EfPlanStore : IPlanStore
{
    private readonly AccountsDbContext _db;

    public EfPlanStore(AccountsDbContext db) => _db = db ?? throw new ArgumentNullException(nameof(db));

    public async Task<IReadOnlyList<PlanRecord>> ListAsync(bool includeInactive, CancellationToken ct)
    {
        var rows = await _db.Plans
            .AsNoTracking()
            .Include(plan => plan.Translations)
            .Where(plan => includeInactive || plan.IsActive)
            .OrderBy(plan => plan.Order)
            .ThenBy(plan => plan.Code)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows.Select(ToRecord).ToArray();
    }

    public async Task<PlanRecord?> FindAsync(Guid id, CancellationToken ct)
    {
        var row = await _db.Plans
            .AsNoTracking()
            .Include(plan => plan.Translations)
            .FirstOrDefaultAsync(plan => plan.Id == id, ct)
            .ConfigureAwait(false);

        return row is null ? null : ToRecord(row);
    }

    public async Task<PlanRecord?> FindByCodeAsync(string code, CancellationToken ct)
    {
        var row = await _db.Plans
            .AsNoTracking()
            .Include(plan => plan.Translations)
            .FirstOrDefaultAsync(plan => plan.Code == code, ct)
            .ConfigureAwait(false);

        return row is null ? null : ToRecord(row);
    }

    public async Task<PlanRecord> AddAsync(PlanDraft draft, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var now = DateTimeOffset.UtcNow;
        var row = new PlanRow
        {
            Id = Guid.NewGuid(),
            Code = draft.Code,
            PriceAmount = draft.PriceAmount,
            Currency = draft.Currency,
            Interval = draft.Interval,
            SearchesPerHour = draft.Quota.SearchesPerHour,
            SearchesPerDay = draft.Quota.SearchesPerDay,
            DownloadsPerDay = draft.Quota.DownloadsPerDay,
            Order = draft.Order,
            IsActive = draft.IsActive,
            CreatedAt = now,
            UpdatedAt = now,
            Translations = draft.Translations
                .Select(translation => new PlanTranslationRow
                {
                    Language = translation.Language,
                    Name = translation.Name,
                    Description = translation.Description,
                })
                .ToList(),
        };

        _db.Plans.Add(row);
        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        return ToRecord(row);
    }

    public async Task<PlanRecord?> UpdateAsync(Guid id, PlanDraft draft, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(draft);

        var row = await _db.Plans
            .Include(plan => plan.Translations)
            .FirstOrDefaultAsync(plan => plan.Id == id, ct)
            .ConfigureAwait(false);

        if (row is null)
        {
            return null;
        }

        row.PriceAmount = draft.PriceAmount;
        row.Currency = draft.Currency;
        row.Interval = draft.Interval;
        row.SearchesPerHour = draft.Quota.SearchesPerHour;
        row.SearchesPerDay = draft.Quota.SearchesPerDay;
        row.DownloadsPerDay = draft.Quota.DownloadsPerDay;
        row.Order = draft.Order;
        row.IsActive = draft.IsActive;
        row.UpdatedAt = DateTimeOffset.UtcNow;

        // Translations are replaced whole: a language the administrator removed has to disappear
        // rather than linger as text nobody asked for.
        row.Translations.Clear();

        foreach (var translation in draft.Translations)
        {
            row.Translations.Add(new PlanTranslationRow
            {
                PlanId = row.Id,
                Language = translation.Language,
                Name = translation.Name,
                Description = translation.Description,
            });
        }

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);

        return ToRecord(row);
    }

    public async Task<PlanRecord> EnsureSeedAsync(FreePlanSeed seed, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(seed);

        var existing = await FindByCodeAsync(seed.Code, ct).ConfigureAwait(false);

        if (existing is not null)
        {
            return existing;
        }

        try
        {
            return await AddAsync(
                new PlanDraft(
                    seed.Code,
                    0m,
                    seed.Currency,
                    seed.Interval,
                    seed.Quota,
                    seed.Order,
                    IsActive: true,
                    seed.Translations),
                ct).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Two hosts starting against one database both tried to seed. The unique index on the
            // code settles it, and the loser reads what the winner wrote.
            return await FindByCodeAsync(seed.Code, ct).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"The plan catalogue could not be seeded with '{seed.Code}'.");
        }
    }

    public async Task AppendEventAsync(PlanEventRecord record, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(record);

        _db.PlanEvents.Add(new PlanEventRow
        {
            Id = record.Id == Guid.Empty ? Guid.NewGuid() : record.Id,
            PlanId = record.PlanId,
            Kind = record.Kind,
            ActorAccountId = record.ActorAccountId,
            ActorEmail = record.ActorEmail,
            OccurredAt = record.OccurredAt,
            Changes = JsonSerializer.Serialize(record.Changes),
        });

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PlanEventRecord>> EventsAsync(Guid planId, int limit, CancellationToken ct)
    {
        var rows = await _db.PlanEvents
            .AsNoTracking()
            .Where(row => row.PlanId == planId)
            .OrderByDescending(row => row.OccurredAt)
            .ThenByDescending(row => row.Seq)
            .Take(Math.Clamp(limit, 1, 200))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        return rows
            .Select(row => new PlanEventRecord(
                row.Id,
                row.PlanId,
                row.Kind,
                row.ActorAccountId,
                row.ActorEmail,
                row.OccurredAt,
                JsonSerializer.Deserialize<Dictionary<string, string>>(row.Changes) ?? []))
            .ToArray();
    }

    private static PlanRecord ToRecord(PlanRow row) =>
        new(
            row.Id,
            row.Code,
            row.PriceAmount,
            row.Currency,
            row.Interval,
            row.Quota,
            row.Order,
            row.IsActive,
            row.Translations
                .OrderBy(translation => translation.Language, StringComparer.Ordinal)
                .Select(translation => new PlanTranslation(translation.Language, translation.Name, translation.Description))
                .ToArray());
}
