namespace Chess.Server.Data;

/// <summary>
/// A match that has started and has no saved result. The row is added when the match starts and removed
/// with the result, so a row that is there when the server starts belongs to a match that a stop or a
/// crash cut off. It then stays until both players have been told.
/// </summary>
public sealed class OpenMatch
{
    // For EF Core, which fills the properties when it loads a row.
    private OpenMatch()
    {
    }

    public OpenMatch(string id, int whiteId, int blackId, DateTimeOffset startedAt)
    {
        Id = id;
        WhiteId = whiteId;
        BlackId = blackId;
        StartedAt = startedAt;
    }

    /// <summary>The match id, as in <see cref="MatchRecord"/>.</summary>
    public string Id { get; private set; } = null!;

    public int WhiteId { get; private set; }

    public int BlackId { get; private set; }

    public DateTimeOffset StartedAt { get; private set; }

    /// <summary>White knows that the match was cut off.</summary>
    public bool WhiteTold { get; private set; }

    /// <summary>Black knows that the match was cut off.</summary>
    public bool BlackTold { get; private set; }
}
