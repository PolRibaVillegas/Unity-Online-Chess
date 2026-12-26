using System.Net;
using System.Net.Mail;

namespace Chess.Server.Auth;

/// <param name="Encrypt">
/// Refuses to continue without a valid encrypted connection. Only the tests turn it off.
/// </param>
internal sealed record SmtpSettings(
    string Host, int Port, bool Encrypt, string Address, string Password, TimeSpan Timeout)
{
    // A record prints every property, and the password must not reach a log.
    public override string ToString() => $"{Address} at {Host}:{Port}";
}

/// <summary>Sends each email through a mail account, with a new connection each time.</summary>
internal sealed class SmtpEmailSender : IEmailSender
{
    private const string SenderName = "Unity Online Chess";

    private readonly SmtpSettings _settings;
    private readonly ILogger<SmtpEmailSender> _logger;

    public SmtpEmailSender(SmtpSettings settings, ILogger<SmtpEmailSender> logger)
    {
        _settings = settings;
        _logger = logger;
        _logger.LogInformation("Login codes are sent by email from {Account}", settings);
    }

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_settings.Timeout);
        try
        {
            // WaitAsync, because the mail client does not stop at once in every phase of the connection.
            await SendOnceAsync(message, limit.Token).WaitAsync(limit.Token);
        }
        catch (Exception exception)
        {
            cancellationToken.ThrowIfCancellationRequested();

            string reason = limit.IsCancellationRequested
                ? $"no answer in {_settings.Timeout.TotalSeconds:0.#} s"
                : exception.InnerException == null
                    ? exception.Message
                    : exception.Message + " " + exception.InnerException.Message;
            _logger.LogError("A login code could not be emailed: {Reason}", reason);
            throw new EmailNotSentException(reason, exception);
        }

        _logger.LogInformation("A login code was emailed");
    }

    private async Task SendOnceAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        using var client = new SmtpClient(_settings.Host, _settings.Port)
        {
            EnableSsl = _settings.Encrypt,
            Credentials = new NetworkCredential(_settings.Address, _settings.Password)
        };
        using var mail = new MailMessage(
            new MailAddress(_settings.Address, SenderName), new MailAddress(message.To))
        {
            Subject = message.Subject,
            Body = message.Body
        };
        await client.SendMailAsync(mail, cancellationToken);
    }
}
