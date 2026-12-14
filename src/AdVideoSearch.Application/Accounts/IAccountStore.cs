using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Accounts;

/// <summary>Why a registration did or did not create an account.</summary>
public enum RegistrationOutcome
{
    Created,
    EmailTaken,
    WeakPassword,
    InvalidEmail,
}

/// <summary>What a password check concluded, which is what the sign-in route answers with.</summary>
public enum SignInOutcome
{
    Success,
    UnknownEmail,
    WrongPassword,
    LockedOut,
    EmailNotConfirmed,
    Suspended,
}

public sealed record RegistrationRequest(string Email, string Password, string DefaultCountry, AccountRole Role);

public sealed record RegistrationResult(RegistrationOutcome Outcome, AccountRecord? Account, string? Detail)
{
    public static RegistrationResult Created(AccountRecord account) => new(RegistrationOutcome.Created, account, null);

    public static RegistrationResult Failed(RegistrationOutcome outcome, string detail) => new(outcome, null, detail);
}

public sealed record PasswordCheck(SignInOutcome Outcome, AccountRecord? Account, TimeSpan RetryAfter)
{
    public static PasswordCheck Success(AccountRecord account) => new(SignInOutcome.Success, account, TimeSpan.Zero);

    public static PasswordCheck Refused(SignInOutcome outcome, TimeSpan retryAfter = default) => new(outcome, null, retryAfter);
}

/// <summary>
/// The account table and the password rules behind it. The implementation is ASP.NET Core
/// Identity's user manager, so the hashing, the lockout counters and the policy are the platform's
/// rather than this product's.
/// </summary>
public interface IAccountStore
{
    Task<RegistrationResult> RegisterAsync(RegistrationRequest request, CancellationToken ct);

    Task<AccountRecord?> FindAsync(Guid id, CancellationToken ct);

    Task<AccountRecord?> FindByEmailAsync(string email, CancellationToken ct);

    /// <summary>
    /// Checks a password and maintains the failed-attempt counter. The caller learns which outcome
    /// it was; the response to the browser does not distinguish an unknown email from a wrong
    /// password, because that difference is an account enumeration oracle.
    /// </summary>
    Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken ct);

    Task<AccountRecord?> SetStatusAsync(Guid id, AccountStatus status, CancellationToken ct);

    Task<IReadOnlyList<AccountRecord>> ListAsync(int limit, CancellationToken ct);

    Task<string?> CreateEmailConfirmationTokenAsync(Guid id, CancellationToken ct);

    Task<bool> ConfirmEmailAsync(Guid id, string token, CancellationToken ct);
}
