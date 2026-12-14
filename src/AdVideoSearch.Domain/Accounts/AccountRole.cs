namespace AdVideoSearch.Domain.Accounts;

/// <summary>
/// Who a user is. Two roles, and the only thing the second one adds is the admin routes.
/// </summary>
public enum AccountRole
{
    User,
    Admin,
}
