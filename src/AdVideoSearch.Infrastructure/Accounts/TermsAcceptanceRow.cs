namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// One recorded acceptance (design 9.1: terms_acceptances). The document and the version are
/// stored, not a boolean, and the address is stored as a hash: proof of what was agreed, without
/// keeping the address it was agreed from.
/// </summary>
public sealed class TermsAcceptanceRow
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public string Document { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public DateTimeOffset AcceptedAt { get; set; }

    public string? IpHash { get; set; }
}
