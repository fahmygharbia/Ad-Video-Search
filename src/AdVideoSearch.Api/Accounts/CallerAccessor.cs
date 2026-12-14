using System.Security.Claims;
using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Api.Accounts;

/// <summary>The claims a session carries, and the only place they are read back.</summary>
internal static class AccountIdentity
{
    public static Guid? IdOf(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    }

    public static string EmailOf(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return principal.FindFirstValue(ClaimTypes.Email) ?? string.Empty;
    }
}

/// <summary>
/// The caller's account, loaded once per request and kept on the request. Every authorization
/// handler, endpoint and owner check reads the same object, so a request cannot act on one account
/// and be authorized as another.
/// </summary>
internal sealed class CallerAccessor
{
    private const string Key = "advideosearch.caller";

    private readonly IAccountStore _accounts;

    public CallerAccessor(IAccountStore accounts) =>
        _accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));

    public async Task<AccountContext?> ResolveAsync(HttpContext http, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);

        if (http.Items.TryGetValue(Key, out var cached))
        {
            return cached as AccountContext;
        }

        var account = await ResolveAsync(http.User, ct).ConfigureAwait(false);

        http.Items[Key] = account;

        return account;
    }

    /// <summary>
    /// Resolves from a principal rather than from <see cref="HttpContext.User"/>, which is what the
    /// cookie's own validation event needs: it runs before the principal is attached to the request.
    /// </summary>
    public async Task<AccountContext?> ResolveAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(principal);

        var id = AccountIdentity.IdOf(principal);

        if (id is null)
        {
            return null;
        }

        var record = await _accounts.FindAsync(id.Value, ct).ConfigureAwait(false);

        return record?.ToContext();
    }

    /// <summary>Keeps an account already resolved for this request, so it is read once.</summary>
    public void Remember(HttpContext http, AccountContext account)
    {
        ArgumentNullException.ThrowIfNull(http);

        http.Items[Key] = account;
    }

    /// <summary>The account behind an authorized request. A null here means the policy did not run.</summary>
    public async Task<AccountContext> RequireAsync(HttpContext http, CancellationToken ct) =>
        await ResolveAsync(http, ct).ConfigureAwait(false)
        ?? throw new InvalidOperationException("The endpoint is not behind an account policy.");
}
