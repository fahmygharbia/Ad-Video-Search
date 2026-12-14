namespace AdVideoSearch.Application.Accounts;

/// <summary>
/// Sends the one message accounts need: the address confirmation link. It is a port so the
/// deployment supplies the transport, and this build supplies a logging one because no SMTP
/// account exists yet (recorded in the README).
/// </summary>
public interface IAccountMailer
{
    Task SendConfirmationAsync(string email, Uri link, CancellationToken ct);
}
