using System.ComponentModel.DataAnnotations;
using AdVideoSearch.Application.Accounts;

namespace AdVideoSearch.Api.Accounts;

/// <summary>Where the account connection string lives in configuration.</summary>
internal static class AccountsConfiguration
{
    public const string ConnectionStringName = "Accounts";
}

/// <summary>
/// The account surface's configuration: the documents a user agrees to, who the administrators
/// are, how long a session lives and the pepper the address hash uses. Validated at startup, so a
/// missing document or a missing pepper fails the deploy rather than the first sign-up.
/// </summary>
public sealed class AccountOptions
{
    public const string SectionName = "Accounts";

    /// <summary>
    /// Whether a new account must confirm its address before the product answers. Off in this
    /// build because no mail transport is registered yet (see README); the gate, the token and the
    /// confirmation route are all here and tested, so turning it on is configuration.
    /// </summary>
    public bool RequireConfirmedEmail { get; set; }

    /// <summary>How long a session lasts before it must be renewed by signing in again.</summary>
    [Range(1, 90)]
    public int CookieDays { get; set; } = 30;

    /// <summary>Where a confirmation link points. Absolute, and it ends in a slash.</summary>
    [Required(AllowEmptyStrings = false)]
    public string PublicBaseUrl { get; set; } = "http://localhost:4200/";

    /// <summary>
    /// The key behind the address hash stored with an acceptance (design 9.1: ip_hash). It is a
    /// secret, so it comes from configuration or the environment and never from the repository.
    /// </summary>
    public string IpHashPepper { get; set; } = string.Empty;

    /// <summary>Emails that become administrators when they register. There is no other route to the admin surface.</summary>
    public string[] AdministratorEmails { get; set; } = [];

    public TermsDocumentOptions[] Terms { get; set; } = [];

    /// <summary>
    /// Fails startup on configuration that would leave the product open: no documents, a duplicate
    /// document, a relative base address, or no pepper in production.
    /// </summary>
    public void Validate(IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);

        if (Terms.Length == 0)
        {
            throw new InvalidOperationException($"{SectionName}:Terms must name at least one document.");
        }

        if (Terms.Any(term => string.IsNullOrWhiteSpace(term.Name) || string.IsNullOrWhiteSpace(term.Version)))
        {
            throw new InvalidOperationException($"{SectionName}:Terms: every document needs a name and a version.");
        }

        var duplicate = Terms
            .GroupBy(term => term.Name, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);

        if (duplicate is not null)
        {
            throw new InvalidOperationException($"{SectionName}:Terms: two documents are named '{duplicate.Key}'.");
        }

        if (!Uri.TryCreate(PublicBaseUrl, UriKind.Absolute, out var baseUrl) || !PublicBaseUrl.EndsWith('/'))
        {
            throw new InvalidOperationException($"{SectionName}:PublicBaseUrl must be an absolute address that ends in a slash.");
        }

        if (!environment.IsDevelopment() && IpHashPepper.Length < 16)
        {
            throw new InvalidOperationException(
                $"{SectionName}:IpHashPepper must be set (at least 16 characters) outside development. It is a secret: supply it from the environment, never from appsettings.");
        }

        _ = baseUrl;
    }

    public AccountSettings ToSettings() => new(
        AdministratorEmails ?? [],
        RequireConfirmedEmail,
        new Uri(PublicBaseUrl, UriKind.Absolute));

    public IReadOnlyList<TermsDocument> ToDocuments() =>
        Terms.Select(term => new TermsDocument(term.Name, term.Version, term.Url)).ToArray();
}

/// <summary>One document in configuration: what it is called, which version is current, where it lives.</summary>
public sealed class TermsDocumentOptions
{
    [Required(AllowEmptyStrings = false)]
    public string Name { get; set; } = string.Empty;

    [Required(AllowEmptyStrings = false)]
    public string Version { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;
}
