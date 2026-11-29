using Chess.Protocol.Auth;

namespace Chess.Server.Data;

/// <summary>A registered account. It is created only after its email has been verified.</summary>
public sealed class User
{
    public const int StartingElo = 1200;
    public const int MaxUsernameLength = AccountRules.MaxUsernameLength;
    public const int MaxEmailLength = AccountRules.MaxEmailLength;

    // For EF Core, which fills the properties when it loads a row.
    private User()
    {
    }

    public User(string username, string email, DateTimeOffset createdAt)
    {
        Username = username;
        UsernameNormalized = AccountNormalizer.Username(username);
        Email = AccountNormalizer.Email(email);
        CreatedAt = createdAt;
    }

    public int Id { get; private set; }

    /// <summary>As the player typed it. This is the name that is shown.</summary>
    public string Username { get; private set; } = null!;

    /// <summary>Lowercase copy with a unique index, so names cannot differ only in capitals.</summary>
    public string UsernameNormalized { get; private set; } = null!;

    public string Email { get; private set; } = null!;

    public int Elo { get; set; } = StartingElo;

    public DateTimeOffset CreatedAt { get; private set; }
}
