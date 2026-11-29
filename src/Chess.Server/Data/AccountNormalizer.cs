namespace Chess.Server.Data;

/// <summary>
/// The form in which names and addresses are compared. Use it on a value before searching for it.
/// It does not validate.
/// </summary>
public static class AccountNormalizer
{
    public static string Username(string username) => username.ToLowerInvariant();

    public static string Email(string email) => email.Trim().ToLowerInvariant();
}
