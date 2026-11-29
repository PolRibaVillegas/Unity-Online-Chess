namespace Chess.Server.Data;

/// <summary>A logged-in device. Only the hash of its token is stored.</summary>
public sealed class Session
{
    // For EF Core, which fills the properties when it loads a row.
    private Session()
    {
    }

    public Session(int userId, byte[] tokenHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        UserId = userId;
        TokenHash = tokenHash;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    /// <summary>For a user that may not be saved yet: both are then saved together.</summary>
    public Session(User user, byte[] tokenHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
        : this(user.Id, tokenHash, createdAt, expiresAt)
    {
        User = user;
    }

    public int Id { get; private set; }

    public int UserId { get; private set; }

    /// <summary>Null unless the query asks for it with Include.</summary>
    public User? User { get; private set; }

    public byte[] TokenHash { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public bool Revoked { get; set; }
}
