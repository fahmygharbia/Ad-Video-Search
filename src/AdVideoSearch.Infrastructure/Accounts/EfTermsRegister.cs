using AdVideoSearch.Application.Accounts;
using Microsoft.EntityFrameworkCore;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// The acceptance log. Rows are appended and never rewritten: an acceptance is a fact about a
/// moment, and current consent is worked out from the versions in the log.
/// </summary>
public sealed class EfTermsRegister : ITermsRegister
{
    private readonly AccountsDbContext _db;

    public EfTermsRegister(AccountsDbContext db) => _db = db ?? throw new ArgumentNullException(nameof(db));

    public async Task RecordAsync(Guid userId, TermsDocument document, string? ipHash, DateTimeOffset now, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(document);

        _db.TermsAcceptances.Add(new TermsAcceptanceRow
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Document = document.Name,
            Version = document.Version,
            AcceptedAt = now,
            IpHash = ipHash,
        });

        await _db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TermsAcceptance>> AcceptedAsync(Guid userId, CancellationToken ct) =>
        await _db.TermsAcceptances
            .AsNoTracking()
            .Where(row => row.UserId == userId)
            .OrderBy(row => row.AcceptedAt)
            .Select(row => new TermsAcceptance(row.Document, row.Version, row.AcceptedAt))
            .ToListAsync(ct)
            .ConfigureAwait(false);
}
