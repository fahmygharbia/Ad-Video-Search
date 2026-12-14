namespace AdVideoSearch.Application.Accounts;

/// <summary>One document a user agrees to, at one version (design 9.1: terms_acceptances).</summary>
public sealed record TermsDocument(string Name, string Version, string Url);

/// <summary>One recorded acceptance: which document, which version, when.</summary>
public sealed record TermsAcceptance(string Document, string Version, DateTimeOffset AcceptedAt);

/// <summary>
/// Where acceptances are written and read. The row carries the document and the version rather
/// than a boolean, so "what did this user agree to" stays answerable after the terms change.
/// </summary>
public interface ITermsRegister
{
    Task RecordAsync(Guid userId, TermsDocument document, string? ipHash, DateTimeOffset now, CancellationToken ct);

    Task<IReadOnlyList<TermsAcceptance>> AcceptedAsync(Guid userId, CancellationToken ct);
}
