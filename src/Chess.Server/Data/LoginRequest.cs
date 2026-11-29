namespace Chess.Server.Data;

/// <summary>A login code that was sent to an email address. The code itself is never stored.</summary>
public sealed class LoginRequest
{
    // For EF Core, which fills the properties when it loads a row.
    private LoginRequest()
    {
    }

    public LoginRequest(
        string email, string? username, byte[] codeHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        Email = AccountNormalizer.Email(email);
        Username = username;
        CodeHash = codeHash;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public int Id { get; private set; }

    public string Email { get; private set; } = null!;

    /// <summary>The name asked for by a new player, kept until the code is verified. Otherwise null.</summary>
    public string? Username { get; private set; }

    public byte[] CodeHash { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public int Attempts { get; set; }

    public bool Consumed { get; set; }
}
