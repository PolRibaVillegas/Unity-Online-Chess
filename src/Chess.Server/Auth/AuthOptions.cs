namespace Chess.Server.Auth;

/// <summary>The "Auth" section of the configuration.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public TimeSpan CodeLifetime { get; set; } = TimeSpan.FromMinutes(4);

    /// <summary>Wrong guesses after which a code stops working.</summary>
    public int MaxCodeAttempts { get; set; } = 5;

    /// <summary>Counted from the login. Using the session does not extend it.</summary>
    public TimeSpan SessionLifetime { get; set; } = TimeSpan.FromDays(30);

    public TimeSpan CodeRequestCooldownPerEmail { get; set; } = TimeSpan.FromMinutes(1);

    public int MaxCodeRequestsPerEmailPerHour { get; set; } = 5;

    public int MaxCodeRequestsPerIpPerHour { get; set; } = 20;

    public int MaxVerificationsPerIp { get; set; } = 30;

    public TimeSpan VerificationWindowPerIp { get; set; } = TimeSpan.FromMinutes(10);

    public bool IsValid() =>
        CodeLifetime >= TimeSpan.FromSeconds(1)
        && MaxCodeAttempts > 0
        && SessionLifetime > TimeSpan.Zero
        && CodeRequestCooldownPerEmail > TimeSpan.Zero
        && MaxCodeRequestsPerEmailPerHour > 0
        && MaxCodeRequestsPerIpPerHour > 0
        && MaxVerificationsPerIp > 0
        && VerificationWindowPerIp > TimeSpan.Zero;
}
