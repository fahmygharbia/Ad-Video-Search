using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// One account as the rest of the application sees it. The password hash never leaves the store
/// that owns it, so no type outside <c>AdVideoSearch.Infrastructure</c> can hold one.
/// </summary>
public sealed record AccountRecord(
    Guid Id,
    string Email,
    AccountRole Role,
    AccountStatus Status,
    string DefaultCountry,
    DateTimeOffset CreatedAt,
    DateTimeOffset? EmailVerifiedAt)
{
    public AccountContext ToContext() => new(Id, Email, Role, Status, DefaultCountry, CreatedAt, EmailVerifiedAt is not null);
}

/// <summary>The signed-in caller: the account plus the one fact the quota ramp needs, its age.</summary>
public sealed record AccountContext(
    Guid Id,
    string Email,
    AccountRole Role,
    AccountStatus Status,
    string DefaultCountry,
    DateTimeOffset CreatedAt,
    bool EmailVerified);
