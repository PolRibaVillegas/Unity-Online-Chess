namespace Chess.Server.Matchmaking;

/// <summary>The server's random choice of colors. The tests replace it to force a color.</summary>
public interface IMatchRandom
{
    /// <summary>True if the player who joined the queue first plays white.</summary>
    bool FirstPlayerIsWhite();
}

public sealed class SystemMatchRandom : IMatchRandom
{
    // Random.Shared can be used from any thread.
    public bool FirstPlayerIsWhite() => Random.Shared.Next(2) == 0;
}
