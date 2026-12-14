using AdVideoSearch.Infrastructure.Accounts;
using Microsoft.Extensions.Logging;

namespace AdVideoSearch.Tests.Unit.Accounts;

/// <summary>
/// The confirmation mailer this build ships writes the confirmation link to the log. This test
/// holds the message it writes, so a change to it is a visible one.
/// </summary>
public sealed class LoggingAccountMailerTests
{
    [Fact]
    public async Task The_confirmation_link_is_logged_and_the_address_is_not()
    {
        var log = new CapturingLogger<LoggingAccountMailer>();
        var mailer = new LoggingAccountMailer(log);
        var link = new Uri("https://example.invalid/api/accounts/confirm?token=abc123");

        await mailer.SendConfirmationAsync("buyer@example.com", link, TestContext.Current.CancellationToken);

        var entry = Assert.Single(log.Entries);
        Assert.Contains(link.ToString(), entry, StringComparison.Ordinal);
        Assert.DoesNotContain("buyer@example.com", entry, StringComparison.Ordinal);
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add(formatter(state, exception));
    }
}
