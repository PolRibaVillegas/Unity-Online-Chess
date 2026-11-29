namespace Chess.Server.Auth;

/// <summary>
/// For development: writes each email to the server log instead of sending it. Anyone who can read
/// the log can use the codes, so a real sender must replace it before others play (Phase 10).
/// </summary>
internal sealed class ConsoleEmailSender : IEmailSender
{
    private readonly ILogger<ConsoleEmailSender> _logger;

    public ConsoleEmailSender(ILogger<ConsoleEmailSender> logger)
    {
        _logger = logger;
    }

    public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        _logger.LogInformation(
            "Email (printed, not sent). To: {To} | Subject: {Subject} | {Body}",
            message.To, message.Subject, message.Body);
        return Task.CompletedTask;
    }
}
