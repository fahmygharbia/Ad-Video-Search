using AdVideoSearch.Domain.Accounts;
using System.ComponentModel.DataAnnotations;
using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// The account table, with ASP.NET Core Identity doing the parts that are easy to get wrong: the
/// password hash, the policy, the failed-attempt counter and the lockout. Nothing here invents a
/// hash or a comparison of its own.
/// </summary>
public sealed class IdentityAccountStore : IAccountStore
{
    private readonly UserManager<AccountUser> _users;
    private readonly AccountsDbContext _db;
    private readonly TimeProvider _clock;

    public IdentityAccountStore(UserManager<AccountUser> users, AccountsDbContext db, TimeProvider clock)
    {
        _users = users ?? throw new ArgumentNullException(nameof(users));
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public async Task<RegistrationResult> RegisterAsync(RegistrationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var email = (request.Email ?? string.Empty).Trim();

        if (!new EmailAddressAttribute().IsValid(email))
        {
            return RegistrationResult.Failed(RegistrationOutcome.InvalidEmail, "That is not an email address.");
        }

        var user = new AccountUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            DefaultCountry = (request.DefaultCountry ?? string.Empty).Trim(),
            Status = AccountStatus.Active,
            CreatedAt = _clock.GetUtcNow(),
            LockoutEnabled = true,
        };

        var created = await _users.CreateAsync(user, request.Password ?? string.Empty).ConfigureAwait(false);

        if (!created.Succeeded)
        {
            var duplicate = created.Errors.Any(error =>
                error.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName));

            return duplicate
                ? RegistrationResult.Failed(RegistrationOutcome.EmailTaken, "An account already uses this email address.")
                : RegistrationResult.Failed(RegistrationOutcome.WeakPassword, Describe(created));
        }

        var added = await _users.AddToRoleAsync(user, AccountRoles.Name(request.Role)).ConfigureAwait(false);

        if (!added.Succeeded)
        {
            // A user without its role is a half-made account, so it is removed rather than left for
            // the sign-in path to treat as a member of nothing.
            await _users.DeleteAsync(user).ConfigureAwait(false);

            return RegistrationResult.Failed(RegistrationOutcome.WeakPassword, Describe(added));
        }

        return RegistrationResult.Created(await ToRecordAsync(user).ConfigureAwait(false));
    }

    public async Task<AccountRecord?> FindAsync(Guid id, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(id.ToString("D")).ConfigureAwait(false);

        return user is null ? null : await ToRecordAsync(user).ConfigureAwait(false);
    }

    public async Task<AccountRecord?> FindByEmailAsync(string email, CancellationToken ct)
    {
        var user = await _users.FindByEmailAsync((email ?? string.Empty).Trim()).ConfigureAwait(false);

        return user is null ? null : await ToRecordAsync(user).ConfigureAwait(false);
    }

    public async Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken ct)
    {
        var user = await _users.FindByEmailAsync((email ?? string.Empty).Trim()).ConfigureAwait(false);

        if (user is null)
        {
            return PasswordCheck.Refused(SignInOutcome.UnknownEmail);
        }

        if (user.Status is AccountStatus.Suspended)
        {
            return PasswordCheck.Refused(SignInOutcome.Suspended);
        }

        if (await _users.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            return PasswordCheck.Refused(SignInOutcome.LockedOut, LockoutRemaining(user));
        }

        if (!await _users.CheckPasswordAsync(user, password ?? string.Empty).ConfigureAwait(false))
        {
            await _users.AccessFailedAsync(user).ConfigureAwait(false);

            return await _users.IsLockedOutAsync(user).ConfigureAwait(false)
                ? PasswordCheck.Refused(SignInOutcome.LockedOut, LockoutRemaining(user))
                : PasswordCheck.Refused(SignInOutcome.WrongPassword);
        }

        await _users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);

        return PasswordCheck.Success(await ToRecordAsync(user).ConfigureAwait(false));
    }

    public async Task<AccountRecord?> SetStatusAsync(Guid id, AccountStatus status, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(id.ToString("D")).ConfigureAwait(false);

        if (user is null)
        {
            return null;
        }

        user.Status = status;
        await _users.UpdateAsync(user).ConfigureAwait(false);

        return await ToRecordAsync(user).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<AccountRecord>> ListAsync(int limit, CancellationToken ct)
    {
        var users = await _db.Users
            .AsNoTracking()
            .OrderBy(user => user.CreatedAt)
            .Take(Math.Clamp(limit, 1, 500))
            .ToListAsync(ct)
            .ConfigureAwait(false);

        var records = new List<AccountRecord>(users.Count);

        foreach (var user in users)
        {
            records.Add(await ToRecordAsync(user).ConfigureAwait(false));
        }

        return records;
    }

    public async Task<string?> CreateEmailConfirmationTokenAsync(Guid id, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(id.ToString("D")).ConfigureAwait(false);

        return user is null ? null : await _users.GenerateEmailConfirmationTokenAsync(user).ConfigureAwait(false);
    }

    public async Task<bool> ConfirmEmailAsync(Guid id, string token, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(id.ToString("D")).ConfigureAwait(false);

        if (user is null || string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var confirmed = await _users.ConfirmEmailAsync(user, token).ConfigureAwait(false);

        if (!confirmed.Succeeded)
        {
            return false;
        }

        user.EmailVerifiedAt = _clock.GetUtcNow();
        await _users.UpdateAsync(user).ConfigureAwait(false);

        return true;
    }

    private TimeSpan LockoutRemaining(AccountUser user)
    {
        var end = user.LockoutEnd;

        if (end is null)
        {
            return TimeSpan.Zero;
        }

        var remaining = end.Value - _clock.GetUtcNow();

        return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
    }

    private async Task<AccountRecord> ToRecordAsync(AccountUser user)
    {
        var roles = await _users.GetRolesAsync(user).ConfigureAwait(false);

        return new AccountRecord(
            user.Id,
            user.Email ?? user.UserName ?? string.Empty,
            roles.Any(role => string.Equals(role, AccountRoles.Administrator, StringComparison.Ordinal))
                ? AccountRole.Admin
                : AccountRole.User,
            user.Status,
            user.DefaultCountry,
            user.CreatedAt,
            user.EmailVerifiedAt);
    }

    private static string Describe(IdentityResult result) =>
        string.Join(" ", result.Errors.Select(error => error.Description));
}
