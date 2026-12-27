namespace Chess.Server.Matchmaking;

/// <summary>The "Matchmaking" section of the configuration.</summary>
public sealed class MatchmakingOptions
{
    public const string SectionName = "Matchmaking";

    /// <summary>
    /// The shortest time between the starts of two matches of one account. A player who searches sooner
    /// waits in the queue. Every match writes to the database while all matches share one lock, so
    /// this stops accounts that start and resign matches without stopping. Zero turns it off.
    /// </summary>
    public TimeSpan TimeBetweenMatches { get; set; } = TimeSpan.FromSeconds(10);

    public bool IsValid() => TimeBetweenMatches >= TimeSpan.Zero && TimeBetweenMatches <= TimeSpan.FromHours(1);
}
