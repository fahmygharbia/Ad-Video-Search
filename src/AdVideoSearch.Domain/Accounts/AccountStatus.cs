namespace AdVideoSearch.Domain.Accounts;

/// <summary>
/// Whether an account may use the product (design 13, M6 "admin suspend"). A suspended account
/// keeps its history and its counters and is refused everywhere except sign-in, which explains
/// itself.
/// </summary>
public enum AccountStatus
{
    Active,
    Suspended,
}
