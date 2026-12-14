using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;
using Microsoft.AspNetCore.Identity;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// The account row (design 9.1: users). Identity supplies the columns it needs for the password
/// hash and the lockout counter; the three the product adds are the default country, the status an
/// administrator can change, and when the account was created.
/// </summary>
public sealed class AccountUser : IdentityUser<Guid>
{
    public string DefaultCountry { get; set; } = string.Empty;

    public AccountStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>When the address was confirmed. Identity keeps the boolean; this keeps the date the design asks for.</summary>
    public DateTimeOffset? EmailVerifiedAt { get; set; }
}
