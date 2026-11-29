namespace Chess.Server.Data;

/// <summary>A login code that was sent to an email address. The code itself is never stored.</summary>
public sealed class LoginRequest
{
    // For EF Core, which fills the properties when it loads a row.
    private LoginRequest()
    {
    }

    public LoginRequest(string email, byte[] codeHash, DateTimeOffset createdAt, DateTimeOffset expiresAt)
    {
        Email = AccountNormalizer.Email(email);
        CodeHash = codeHash;
        CreatedAt = createdAt;
        ExpiresAt = expiresAt;
    }

    public int Id { get; private set; }

    public string Email { get; private set; } = null!;

    public byte[] CodeHash { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset ExpiresAt { get; private set; }

    public int Attempts { get; set; }

    /// <summary>The code can no longer be used: it logged someone in, or a newer one replaced it.</summary>
    public bool Consumed { get; set; }
}
