namespace Chess.Server.Auth;

public sealed record EmailMessage(string To, string Subject, string Body);

/// <summary>The email could not be handed to the mail provider. The sender has already logged why.</summary>
public sealed class EmailNotSentException : Exception
{
    public EmailNotSentException(string message, Exception? cause = null) : base(message, cause)
    {
    }
}

public interface IEmailSender
{
    /// <exception cref="EmailNotSentException">It was not sent.</exception>
    Task SendAsync(EmailMessage message, CancellationToken cancellationToken);
}
