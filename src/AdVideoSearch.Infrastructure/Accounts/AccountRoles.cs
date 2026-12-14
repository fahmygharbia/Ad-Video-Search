using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// The one place an <see cref="AccountRole"/> becomes the name Identity stores. Every other type
/// compares the enum, so a role is never identified by a string literal.
/// </summary>
public static class AccountRoles
{
    public const string Administrator = "Admin";
    public const string Member = "User";

    public static string Name(AccountRole role) => role switch
    {
        AccountRole.Admin => Administrator,
        AccountRole.User => Member,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "No stored name for this role."),
    };

    public static AccountRole Parse(string? name) =>
        string.Equals(name, Administrator, StringComparison.Ordinal) ? AccountRole.Admin : AccountRole.User;

    /// <summary>Both roles exist from the first migration, so adding one to a new account cannot fail.</summary>
    public static IReadOnlyList<string> All { get; } = [Administrator, Member];
}
