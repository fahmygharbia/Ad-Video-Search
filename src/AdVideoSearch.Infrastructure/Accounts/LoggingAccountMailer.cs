using AdVideoSearch.Application.Accounts;
using Microsoft.Extensions.Logging;

namespace AdVideoSearch.Infrastructure.Accounts;

/// <summary>
/// The confirmation sender this build ships: it writes the link to the log so a developer can
/// finish a registration without an SMTP account. It is a development transport and says so in the
/// README; a deployment with a mail provider registers its own <see cref="IAccountMailer"/>.
/// </summary>
public sealed class LoggingAccountMailer : IAccountMailer
{
    private readonly ILogger<LoggingAccountMailer> _logger;

    public LoggingAccountMailer(ILogger<LoggingAccountMailer> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    public Task SendConfirmationAsync(string email, Uri link, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(email);
        ArgumentNullException.ThrowIfNull(link);

        _logger.LogInformation(
            "Account confirmation requested (no mail transport is configured, so the link is logged): {Link}",
            link);

        return Task.CompletedTask;
    }
}
