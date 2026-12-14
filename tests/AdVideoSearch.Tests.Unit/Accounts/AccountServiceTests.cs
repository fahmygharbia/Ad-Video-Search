using AdVideoSearch.Application.Accounts;
using AdVideoSearch.Domain.Accounts;
using AdVideoSearch.Domain;

namespace AdVideoSearch.Tests.Unit.Accounts;

/// <summary>
/// The account rules themselves: registration with the terms in the same step, the confirmation
/// gate, and the two things an administrator may not do.
/// </summary>
public sealed class AccountServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private static readonly TermsDocument Terms = new("terms-of-service", "1.0", "https://example.invalid/terms");
    private static readonly TermsDocument Privacy = new("privacy-policy", "1.0", "https://example.invalid/privacy");

    [Fact]
    public async Task Registering_puts_the_new_account_on_the_free_plan_in_the_same_step()
    {
        var plans = new RecordingPlanStarter();
        var service = Build(new FakeAccountStore(), new FakeTermsRegister(), new RecordingMailer(), plans: plans);

        var result = await service.RegisterAsync(Current("buyer@example.com"), ipHash: null, TestContext.Current.CancellationToken);

        var started = Assert.Single(plans.Started);

        Assert.Equal(result.Account!.Id, started.AccountId);
        Assert.Equal(Now, started.Now);
    }

    [Fact]
    public async Task Registering_without_the_current_terms_creates_nothing()
    {
        var store = new FakeAccountStore();
        var service = Build(store, new FakeTermsRegister(), new RecordingMailer());

        var result = await service.RegisterAsync(
            new SignUpRequest("buyer@example.com", "Buyer-Passw0rd", "Egypt", [new TermsAcceptanceRequest("terms-of-service", "0.9")]),
            ipHash: null,
            TestContext.Current.CancellationToken);

        Assert.Equal(SignUpOutcome.TermsNotAccepted, result.Outcome);
        Assert.Empty(store.Created);
        Assert.Contains(result.Unaccepted, document => document.Name == "privacy-policy");
        Assert.Contains(result.Unaccepted, document => document.Name == "terms-of-service");
    }

    [Fact]
    public async Task Registering_records_every_document_at_its_version_and_the_moment_it_happened()
    {
        var terms = new FakeTermsRegister();
        var service = Build(new FakeAccountStore(), terms, new RecordingMailer());

        var result = await service.RegisterAsync(Current("buyer@example.com"), ipHash: "abc", TestContext.Current.CancellationToken);

        Assert.Equal(SignUpOutcome.Created, result.Outcome);
        Assert.Equal(2, terms.Recorded.Count);
        Assert.All(terms.Recorded, record =>
        {
            Assert.Equal(Now, record.AcceptedAt);
            Assert.Equal("abc", record.IpHash);
            Assert.Equal("1.0", record.Document.Version);
        });
    }

    [Fact]
    public async Task A_taken_email_is_reported_as_a_conflict_rather_than_a_failure()
    {
        var store = new FakeAccountStore { RegisterOutcome = RegistrationOutcome.EmailTaken };
        var service = Build(store, new FakeTermsRegister(), new RecordingMailer());

        var result = await service.RegisterAsync(Current("taken@example.com"), null, TestContext.Current.CancellationToken);

        Assert.Equal(SignUpOutcome.EmailTaken, result.Outcome);
        Assert.Contains("already uses this email", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_configured_administrator_registers_as_an_administrator()
    {
        var store = new FakeAccountStore();
        var service = Build(store, new FakeTermsRegister(), new RecordingMailer(), administrators: ["admin@advideosearch.test"]);

        var result = await service.RegisterAsync(Current("admin@advideosearch.test"), null, TestContext.Current.CancellationToken);

        Assert.Equal(SignUpOutcome.Created, result.Outcome);
        Assert.Equal(AccountRole.Admin, store.Created.Single().Role);
    }

    [Fact]
    public async Task Registration_sends_a_confirmation_link_when_the_address_must_be_confirmed()
    {
        var mailer = new RecordingMailer();
        var service = Build(new FakeAccountStore(), new FakeTermsRegister(), mailer, requireConfirmedEmail: true);

        await service.RegisterAsync(Current("buyer@example.com"), null, TestContext.Current.CancellationToken);

        Assert.Single(mailer.Sent);
        Assert.Contains("api/accounts/confirm", mailer.Sent[0].Link.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_unconfirmed_address_cannot_sign_in_when_confirmation_is_required()
    {
        var store = new FakeAccountStore { SignInOutcome = SignInOutcome.Success, EmailVerified = false };
        var service = Build(store, new FakeTermsRegister(), new RecordingMailer(), requireConfirmedEmail: true);

        var check = await service.SignInAsync("buyer@example.com", "Buyer-Passw0rd", TestContext.Current.CancellationToken);

        Assert.Equal(SignInOutcome.EmailNotConfirmed, check.Outcome);
    }

    [Fact]
    public async Task An_unconfirmed_address_signs_in_when_confirmation_is_not_required()
    {
        var store = new FakeAccountStore { SignInOutcome = SignInOutcome.Success, EmailVerified = false };
        var service = Build(store, new FakeTermsRegister(), new RecordingMailer());

        var check = await service.SignInAsync("buyer@example.com", "Buyer-Passw0rd", TestContext.Current.CancellationToken);

        Assert.Equal(SignInOutcome.Success, check.Outcome);
    }

    [Fact]
    public async Task A_stale_version_cannot_be_accepted_but_the_current_one_can()
    {
        var service = Build(new FakeAccountStore(), new FakeTermsRegister(), new RecordingMailer());
        var account = Account(AccountRole.User);

        Assert.Equal(
            TermsAcceptanceOutcome.NotCurrentVersion,
            await service.AcceptTermsAsync(account, "terms-of-service", "0.9", null, TestContext.Current.CancellationToken));

        Assert.Equal(
            TermsAcceptanceOutcome.UnknownDocument,
            await service.AcceptTermsAsync(account, "marketing", "1.0", null, TestContext.Current.CancellationToken));

        Assert.Equal(
            TermsAcceptanceOutcome.Accepted,
            await service.AcceptTermsAsync(account, "terms-of-service", "1.0", "abc", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task An_administrator_cannot_suspend_themselves_or_act_as_a_member()
    {
        var store = new FakeAccountStore();
        var service = Build(store, new FakeTermsRegister(), new RecordingMailer());
        var admin = Account(AccountRole.Admin);

        var self = await service.SetStatusAsync(admin, admin.Id, AccountStatus.Suspended, TestContext.Current.CancellationToken);
        var member = await service.SetStatusAsync(Account(AccountRole.User), admin.Id, AccountStatus.Suspended, TestContext.Current.CancellationToken);

        Assert.Equal(StatusChangeOutcome.SelfSuspension, self.Outcome);
        Assert.Equal(StatusChangeOutcome.NotPermitted, member.Outcome);
        Assert.Empty(store.StatusChanges);
    }

    [Fact]
    public async Task An_administrator_suspends_and_reinstates_another_account()
    {
        var store = new FakeAccountStore();
        var service = Build(store, new FakeTermsRegister(), new RecordingMailer());
        var admin = Account(AccountRole.Admin);
        var target = Account(AccountRole.User);

        var suspended = await service.SetStatusAsync(admin, target.Id, AccountStatus.Suspended, TestContext.Current.CancellationToken);
        var activated = await service.SetStatusAsync(admin, target.Id, AccountStatus.Active, TestContext.Current.CancellationToken);

        Assert.Equal(StatusChangeOutcome.Done, suspended.Outcome);
        Assert.Equal(StatusChangeOutcome.Done, activated.Outcome);
        Assert.Equal([AccountStatus.Suspended, AccountStatus.Active], store.StatusChanges);
    }

    [Fact]
    public async Task Suspending_an_account_that_does_not_exist_says_so()
    {
        var service = Build(new FakeAccountStore { Known = false }, new FakeTermsRegister(), new RecordingMailer());

        var change = await service.SetStatusAsync(Account(AccountRole.Admin), Guid.NewGuid(), AccountStatus.Suspended, TestContext.Current.CancellationToken);

        Assert.Equal(StatusChangeOutcome.NotFound, change.Outcome);
    }

    private static AccountService Build(
        FakeAccountStore store,
        FakeTermsRegister terms,
        RecordingMailer mailer,
        bool requireConfirmedEmail = false,
        IReadOnlyList<string>? administrators = null,
        RecordingPlanStarter? plans = null) =>
        new(
            store,
            terms,
            new TermsPolicy([Terms, Privacy]),
            new AccountSettings(administrators ?? [], requireConfirmedEmail, new Uri("http://localhost/")),
            mailer,
            plans ?? new RecordingPlanStarter(),
            new TestClock(Now));

    private static SignUpRequest Current(string email) => new(
        email,
        "Buyer-Passw0rd",
        "Egypt",
        [new TermsAcceptanceRequest("terms-of-service", "1.0"), new TermsAcceptanceRequest("privacy-policy", "1.0")]);

    private static AccountContext Account(AccountRole role) => new(
        Guid.NewGuid(),
        "buyer@example.com",
        role,
        AccountStatus.Active,
        "Egypt",
        Now.AddDays(-30),
        EmailVerified: true);

    private sealed class FakeAccountStore : IAccountStore
    {
        public RegistrationOutcome RegisterOutcome { get; set; } = RegistrationOutcome.Created;

        public SignInOutcome SignInOutcome { get; set; } = SignInOutcome.Success;

        public bool EmailVerified { get; set; } = true;

        public bool Known { get; set; } = true;

        public List<AccountRecord> Created { get; } = [];

        public List<AccountStatus> StatusChanges { get; } = [];

        public Task<RegistrationResult> RegisterAsync(RegistrationRequest request, CancellationToken ct)
        {
            if (RegisterOutcome is not RegistrationOutcome.Created)
            {
                return Task.FromResult(RegistrationResult.Failed(RegisterOutcome, "refused"));
            }

            var account = new AccountRecord(Guid.NewGuid(), request.Email, request.Role, AccountStatus.Active, request.DefaultCountry, Now, null);
            Created.Add(account);

            return Task.FromResult(RegistrationResult.Created(account));
        }

        public Task<AccountRecord?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult<AccountRecord?>(null);

        public Task<AccountRecord?> FindByEmailAsync(string email, CancellationToken ct) => Task.FromResult<AccountRecord?>(null);

        public Task<PasswordCheck> CheckPasswordAsync(string email, string password, CancellationToken ct) =>
            Task.FromResult(SignInOutcome is SignInOutcome.Success
                ? PasswordCheck.Success(new AccountRecord(Guid.NewGuid(), email, AccountRole.User, AccountStatus.Active, "Egypt", Now, EmailVerified ? Now : null))
                : PasswordCheck.Refused(SignInOutcome));

        public Task<AccountRecord?> SetStatusAsync(Guid id, AccountStatus status, CancellationToken ct)
        {
            if (!Known)
            {
                return Task.FromResult<AccountRecord?>(null);
            }

            StatusChanges.Add(status);

            return Task.FromResult<AccountRecord?>(new AccountRecord(id, "buyer@example.com", AccountRole.User, status, "Egypt", Now, Now));
        }

        public Task<IReadOnlyList<AccountRecord>> ListAsync(int limit, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AccountRecord>>(Created);

        public Task<string?> CreateEmailConfirmationTokenAsync(Guid id, CancellationToken ct) => Task.FromResult<string?>("token");

        public Task<bool> ConfirmEmailAsync(Guid id, string token, CancellationToken ct) => Task.FromResult(true);
    }

    private sealed class FakeTermsRegister : ITermsRegister
    {
        public List<(TermsDocument Document, string? IpHash, DateTimeOffset AcceptedAt)> Recorded { get; } = [];

        public Task RecordAsync(Guid userId, TermsDocument document, string? ipHash, DateTimeOffset now, CancellationToken ct)
        {
            Recorded.Add((document, ipHash, now));

            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<TermsAcceptance>> AcceptedAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TermsAcceptance>>([]);
    }

    private sealed class RecordingMailer : IAccountMailer
    {
        public List<(string Email, Uri Link)> Sent { get; } = [];

        public Task SendConfirmationAsync(string email, Uri link, CancellationToken ct)
        {
            Sent.Add((email, link));

            return Task.CompletedTask;
        }
    }
}
