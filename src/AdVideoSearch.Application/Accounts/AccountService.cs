using AdVideoSearch.Application.Billing;
using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Application.Accounts;

/// <summary>What a registration asked for.</summary>
public sealed record SignUpRequest(
    string Email,
    string Password,
    string DefaultCountry,
    IReadOnlyList<TermsAcceptanceRequest> Terms);

/// <summary>One document the caller says it accepted, at the version it was shown.</summary>
public sealed record TermsAcceptanceRequest(string Document, string Version);

public enum SignUpOutcome
{
    Created,
    TermsNotAccepted,
    EmailTaken,
    WeakPassword,
    InvalidEmail,
}

public sealed record SignUpResult(SignUpOutcome Outcome, AccountRecord? Account, string Message, IReadOnlyList<TermsDocument> Unaccepted)
{
    public static SignUpResult Created(AccountRecord account) => new(SignUpOutcome.Created, account, string.Empty, []);

    public static SignUpResult Failed(SignUpOutcome outcome, string message, IReadOnlyList<TermsDocument>? unaccepted = null) =>
        new(outcome, null, message, unaccepted ?? []);
}

/// <summary>What happened when a user accepted a document.</summary>
public enum TermsAcceptanceOutcome
{
    Accepted,
    UnknownDocument,
    NotCurrentVersion,
}

/// <summary>Why a status change was allowed or refused.</summary>
public enum StatusChangeOutcome
{
    Done,
    NotPermitted,
    SelfSuspension,
    NotFound,
}

/// <summary>Whether an administrator's suspension or reinstatement was allowed, and why not.</summary>
public sealed record StatusChange(StatusChangeOutcome Outcome, string Message)
{
    public static StatusChange Done() => new(StatusChangeOutcome.Done, string.Empty);

    public static StatusChange Refused(StatusChangeOutcome outcome, string message) => new(outcome, message);
}

/// <summary>What an account has agreed to, and what is still owed.</summary>
public sealed record TermsStatus(
    IReadOnlyList<TermsDocument> Current,
    IReadOnlyList<TermsAcceptance> Accepted,
    IReadOnlyList<TermsDocument> Unaccepted);

/// <summary>
/// Registration, sign-in, terms acceptance and suspension: the rules of an account, kept out of the
/// HTTP layer so the same rules are the ones the tests exercise and the ones a second front end
/// would meet.
/// </summary>
public sealed class AccountService
{
    private readonly IAccountStore _accounts;
    private readonly ITermsRegister _terms;
    private readonly TermsPolicy _policy;
    private readonly AccountSettings _settings;
    private readonly IAccountMailer _mailer;
    private readonly IAccountPlanStarter _plans;
    private readonly TimeProvider _clock;

    public AccountService(
        IAccountStore accounts,
        ITermsRegister terms,
        TermsPolicy policy,
        AccountSettings settings,
        IAccountMailer mailer,
        IAccountPlanStarter plans,
        TimeProvider clock)
    {
        _accounts = accounts ?? throw new ArgumentNullException(nameof(accounts));
        _terms = terms ?? throw new ArgumentNullException(nameof(terms));
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _mailer = mailer ?? throw new ArgumentNullException(nameof(mailer));
        _plans = plans ?? throw new ArgumentNullException(nameof(plans));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
    }

    public TermsPolicy Terms => _policy;

    /// <summary>
    /// Registers an account. The terms are checked first: an account that exists without a recorded
    /// acceptance would be an account using the product on consent nobody wrote down.
    /// </summary>
    public async Task<SignUpResult> RegisterAsync(SignUpRequest request, string? ipHash, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var offered = (request.Terms ?? [])
            .Select(term => new TermsAcceptance(term.Document ?? string.Empty, term.Version ?? string.Empty, default))
            .ToArray();

        var unaccepted = _policy.Unaccepted(offered);

        if (unaccepted.Count > 0)
        {
            return SignUpResult.Failed(
                SignUpOutcome.TermsNotAccepted,
                $"Accept {Names(unaccepted)} at the current version to create an account.",
                unaccepted);
        }

        var role = _settings.IsAdministrator(request.Email ?? string.Empty) ? AccountRole.Admin : AccountRole.User;

        var created = await _accounts
            .RegisterAsync(
                new RegistrationRequest(
                    request.Email ?? string.Empty,
                    request.Password ?? string.Empty,
                    request.DefaultCountry ?? string.Empty,
                    role),
                ct)
            .ConfigureAwait(false);

        if (created.Account is null)
        {
            return created.Outcome switch
            {
                RegistrationOutcome.EmailTaken => SignUpResult.Failed(SignUpOutcome.EmailTaken, "An account already uses this email address."),
                RegistrationOutcome.InvalidEmail => SignUpResult.Failed(SignUpOutcome.InvalidEmail, "That is not an email address."),
                _ => SignUpResult.Failed(SignUpOutcome.WeakPassword, created.Detail ?? "That password is not strong enough."),
            };
        }

        var now = _clock.GetUtcNow();

        foreach (var document in _policy.Documents)
        {
            await _terms.RecordAsync(created.Account.Id, document, ipHash, now, ct).ConfigureAwait(false);
        }

        // Every account is on a plan from the moment it exists, so the quota gate never has to
        // answer "no plan" and a new account starts on the free one.
        await _plans.StartFreeAsync(created.Account.Id, now, ct).ConfigureAwait(false);

        if (_settings.RequireConfirmedEmail)
        {
            await SendConfirmationAsync(created.Account, ct).ConfigureAwait(false);
        }

        return SignUpResult.Created(created.Account);
    }

    /// <summary>Checks a password. The store owns the lockout counter; this owns what the caller is told.</summary>
    public async Task<PasswordCheck> SignInAsync(string email, string password, CancellationToken ct)
    {
        var check = await _accounts.CheckPasswordAsync(email, password, ct).ConfigureAwait(false);

        if (check.Outcome is SignInOutcome.Success
            && _settings.RequireConfirmedEmail
            && check.Account is { EmailVerifiedAt: null })
        {
            return PasswordCheck.Refused(SignInOutcome.EmailNotConfirmed);
        }

        return check;
    }

    /// <summary>Records an acceptance at the version the user was shown, or refuses a stale one.</summary>
    public async Task<TermsAcceptanceOutcome> AcceptTermsAsync(
        AccountContext account,
        string document,
        string version,
        string? ipHash,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);

        var current = _policy.Current(document ?? string.Empty);

        if (current is null)
        {
            return TermsAcceptanceOutcome.UnknownDocument;
        }

        if (!string.Equals(current.Version, version, StringComparison.Ordinal))
        {
            return TermsAcceptanceOutcome.NotCurrentVersion;
        }

        await _terms.RecordAsync(account.Id, current, ipHash, _clock.GetUtcNow(), ct).ConfigureAwait(false);

        return TermsAcceptanceOutcome.Accepted;
    }

    public async Task<TermsStatus> TermsStatusAsync(AccountContext account, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);

        var accepted = await _terms.AcceptedAsync(account.Id, ct).ConfigureAwait(false);

        return new TermsStatus(_policy.Documents, accepted, _policy.Unaccepted(accepted));
    }

    /// <summary>
    /// Suspends or reinstates an account. An administrator cannot suspend themselves: the one
    /// account that can undo a suspension must not be the account that cannot sign in.
    /// </summary>
    public async Task<StatusChange> SetStatusAsync(AccountContext caller, Guid targetId, AccountStatus status, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(caller);

        if (caller.Role is not AccountRole.Admin)
        {
            return StatusChange.Refused(StatusChangeOutcome.NotPermitted, "Only an administrator can change an account's status.");
        }

        if (targetId == caller.Id && status is AccountStatus.Suspended)
        {
            return StatusChange.Refused(StatusChangeOutcome.SelfSuspension, "You cannot suspend your own account.");
        }

        var updated = await _accounts.SetStatusAsync(targetId, status, ct).ConfigureAwait(false);

        return updated is null
            ? StatusChange.Refused(StatusChangeOutcome.NotFound, "No account has that id.")
            : StatusChange.Done();
    }

    public Task<IReadOnlyList<AccountRecord>> ListAsync(int limit, CancellationToken ct) => _accounts.ListAsync(limit, ct);

    /// <summary>One account by id, which the admin surface reads before it acts on one.</summary>
    public Task<AccountRecord?> FindAsync(Guid id, CancellationToken ct) => _accounts.FindAsync(id, ct);

    /// <summary>Sends (or re-sends) the confirmation link for an account.</summary>
    public async Task SendConfirmationAsync(AccountRecord account, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);

        var token = await _accounts.CreateEmailConfirmationTokenAsync(account.Id, ct).ConfigureAwait(false);

        if (token is null)
        {
            return;
        }

        var link = new Uri(
            _settings.PublicBaseUrl,
            $"api/accounts/confirm?account={account.Id:D}&token={Uri.EscapeDataString(token)}");

        await _mailer.SendConfirmationAsync(account.Email, link, ct).ConfigureAwait(false);
    }

    public Task<bool> ConfirmEmailAsync(Guid accountId, string token, CancellationToken ct) =>
        _accounts.ConfirmEmailAsync(accountId, token, ct);

    private static string Names(IReadOnlyList<TermsDocument> documents) =>
        string.Join(" and ", documents.Select(document => $"{document.Name} {document.Version}"));
}
