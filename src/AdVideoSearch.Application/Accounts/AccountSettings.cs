namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// The account rules that are configuration rather than code: who is an administrator, whether an
/// address must be confirmed before the product answers, and where the confirmation link points.
/// </summary>
public sealed record AccountSettings(
    IReadOnlyList<string> AdministratorEmails,
    bool RequireConfirmedEmail,
    Uri PublicBaseUrl)
{
    /// <summary>An administrator is named by configuration, so there is no self-serve route to the admin surface.</summary>
    public bool IsAdministrator(string email) =>
        AdministratorEmails.Any(candidate => string.Equals(candidate, email, StringComparison.OrdinalIgnoreCase));
}
