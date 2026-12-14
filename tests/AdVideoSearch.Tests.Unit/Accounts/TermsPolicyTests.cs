using AdVideoSearch.Application.Accounts;

namespace AdVideoSearch.Tests.Unit.Accounts;

/// <summary>
/// The terms rule: an acceptance counts only at the current version, so publishing a new version
/// puts every user back through the gate instead of silently keeping the old consent.
/// </summary>
public sealed class TermsPolicyTests
{
    private static readonly TermsDocument Terms = new("terms-of-service", "2.0", "https://example.invalid/terms");
    private static readonly TermsDocument Privacy = new("privacy-policy", "1.0", "https://example.invalid/privacy");

    [Fact]
    public void Nothing_accepted_means_both_documents_are_owed()
    {
        var policy = new TermsPolicy([Terms, Privacy]);

        var unaccepted = policy.Unaccepted([]);

        Assert.Equal(2, unaccepted.Count);
        Assert.Contains(unaccepted, document => document.Name == "terms-of-service");
        Assert.Contains(unaccepted, document => document.Name == "privacy-policy");
    }

    [Fact]
    public void Accepting_the_current_version_of_every_document_closes_the_gate()
    {
        var policy = new TermsPolicy([Terms, Privacy]);

        var unaccepted = policy.Unaccepted([
            new TermsAcceptance("terms-of-service", "2.0", DateTimeOffset.UnixEpoch),
            new TermsAcceptance("privacy-policy", "1.0", DateTimeOffset.UnixEpoch),
        ]);

        Assert.Empty(unaccepted);
    }

    [Fact]
    public void An_old_version_does_not_count_after_the_document_changes()
    {
        var policy = new TermsPolicy([Terms, Privacy]);

        var unaccepted = policy.Unaccepted([
            new TermsAcceptance("terms-of-service", "1.0", DateTimeOffset.UnixEpoch),
            new TermsAcceptance("privacy-policy", "1.0", DateTimeOffset.UnixEpoch),
        ]);

        Assert.Single(unaccepted);
        Assert.Equal("terms-of-service", unaccepted[0].Name);
        Assert.Equal("2.0", unaccepted[0].Version);
    }

    [Fact]
    public void An_acceptance_of_a_document_we_no_longer_publish_does_not_help()
    {
        var policy = new TermsPolicy([Terms]);

        var unaccepted = policy.Unaccepted([
            new TermsAcceptance("old-marketing-consent", "1.0", DateTimeOffset.UnixEpoch),
        ]);

        Assert.Single(unaccepted);
        Assert.Equal("terms-of-service", unaccepted[0].Name);
    }

    [Fact]
    public void The_current_document_is_found_by_name_and_nothing_else()
    {
        var policy = new TermsPolicy([Terms, Privacy]);

        Assert.Equal("2.0", policy.Current("terms-of-service")?.Version);
        Assert.Null(policy.Current("Terms-Of-Service"));
        Assert.Null(policy.Current("terms"));
    }

    [Fact]
    public void Two_documents_with_one_name_are_a_configuration_error()
    {
        var error = Assert.Throws<ArgumentException>(() => new TermsPolicy([
            Terms,
            new TermsDocument("terms-of-service", "3.0", "https://example.invalid/terms-3"),
        ]));

        Assert.Contains("terms-of-service", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void No_documents_is_a_configuration_error()
    {
        Assert.Throws<ArgumentException>(() => new TermsPolicy([]));
    }
}
