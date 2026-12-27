using Chess.Protocol.Auth;

namespace Chess.Server.Auth;

/// <summary>
/// Chooses how login codes are sent, from the "Email" section of the configuration:
/// "Sender" is Console (the default) or Gmail, which also needs "Address" and "Password".
/// The password belongs in the environment variable Email__Password, never in a file of the repository.
/// </summary>
internal static class EmailSetup
{
    private const string SenderKey = "Email:Sender";
    private const string AddressKey = "Email:Address";
    private const string PasswordKey = "Email:Password";

    // The client waits 10 seconds for the reply to a code request.
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(8);

    /// <summary>Throws when the settings are not usable, so the server does not start with them.</summary>
    public static IEmailSender Create(IConfiguration configuration, bool isDevelopment, ILoggerFactory loggers)
    {
        string sender = configuration[SenderKey] ?? "Console";

        if (sender.Equals("Console", StringComparison.OrdinalIgnoreCase))
        {
            if (!isDevelopment)
            {
                throw new InvalidOperationException(
                    $"{SenderKey} is Console, which prints the login codes in the log. "
                    + $"That is only allowed in development. Start the server with --{SenderKey}=Gmail.");
            }

            return new ConsoleEmailSender(loggers.CreateLogger<ConsoleEmailSender>());
        }

        if (!sender.Equals("Gmail", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"{SenderKey} must be Console or Gmail, not \"{sender}\".");
        }

        string address = configuration[AddressKey]?.Trim() ?? "";
        if (!AccountRules.IsValidEmail(address))
        {
            throw new InvalidOperationException(
                $"{SenderKey} is Gmail, but there is no valid Gmail address. Set the environment variable "
                + "Email__Address, then start the server from a new window.");
        }

        // Google shows the app password in groups separated by spaces, which are not part of it.
        string password = string.Concat((configuration[PasswordKey] ?? "").Where(c => !char.IsWhiteSpace(c)));
        if (password.Length == 0)
        {
            throw new InvalidOperationException(
                $"{SenderKey} is Gmail, but there is no app password. Set the environment variable "
                + "Email__Password, then start the server from a new window.");
        }

        return new SmtpEmailSender(
            new SmtpSettings("smtp.gmail.com", 587, Encrypt: true, address, password, SendTimeout),
            loggers.CreateLogger<SmtpEmailSender>());
    }
}
