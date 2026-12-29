namespace Chess.Server.Data;

/// <summary>
/// A finished, rated match. It is saved in the same transaction that updates both players' Elo,
/// and its key is the match id, so a match can never be saved twice.
/// </summary>
public sealed class MatchRecord
{
    public const int MaxIdLength = 32;
    public const int MaxResultLength = 8;
    public const int MaxReasonLength = 40;

    // For EF Core, which fills the properties when it loads a row.
    private MatchRecord()
    {
    }

    public MatchRecord(FinishedMatch match, int whiteEloBefore, int blackEloBefore, int whiteEloAfter, int blackEloAfter)
    {
        Id = match.MatchId;
        WhiteId = match.WhiteId;
        BlackId = match.BlackId;
        Result = match.Result;
        Reason = match.Reason;
        StartFen = match.StartFen;
        Moves = match.Moves;
        StartedAt = match.StartedAt;
        EndedAt = match.EndedAt;
        InitialSeconds = match.Times?.InitialSeconds;
        MoveClocks = match.Times?.MoveClocks;
        WhiteMsLeft = match.Times?.WhiteMsLeft;
        BlackMsLeft = match.Times?.BlackMsLeft;
        WhiteEloBefore = whiteEloBefore;
        BlackEloBefore = blackEloBefore;
        WhiteEloAfter = whiteEloAfter;
        BlackEloAfter = blackEloAfter;
    }

    /// <summary>The match id, as sent in the protocol messages and written in the logs.</summary>
    public string Id { get; private set; } = null!;

    public int WhiteId { get; private set; }

    public int BlackId { get; private set; }

    /// <summary>One of the protocol's <c>GameResults</c>: white, black or draw.</summary>
    public string Result { get; private set; } = null!;

    /// <summary>One of the protocol's <c>GameOverReasons</c>, such as checkmate or timeout.</summary>
    public string Reason { get; private set; } = null!;

    /// <summary>The starting position, or null for the standard one.</summary>
    public string? StartFen { get; private set; }

    /// <summary>The moves in coordinate notation, separated by spaces, such as "e2e4 e7e5 e7e8q". Empty if none.</summary>
    public string Moves { get; private set; } = null!;

    public DateTimeOffset StartedAt { get; private set; }

    public DateTimeOffset EndedAt { get; private set; }

    // The times were not saved before protocol version 6: all four are null for those matches.

    /// <summary>What each player started with.</summary>
    public int? InitialSeconds { get; private set; }

    /// <summary>
    /// For each move in <see cref="Moves"/>, what its player had left after it, in milliseconds, separated by
    /// spaces, such as "300000 298512". Empty if there are no moves.
    /// </summary>
    public string? MoveClocks { get; private set; }

    /// <summary>What White had left at the end of the match, in milliseconds.</summary>
    public long? WhiteMsLeft { get; private set; }

    /// <summary>What Black had left at the end of the match, in milliseconds.</summary>
    public long? BlackMsLeft { get; private set; }

    public int WhiteEloBefore { get; private set; }

    public int BlackEloBefore { get; private set; }

    public int WhiteEloAfter { get; private set; }

    public int BlackEloAfter { get; private set; }
}

/// <summary>What the matchmaker knows about a match that has just ended, before it is rated and saved.</summary>
/// <param name="StartFen">Null for the standard starting position.</param>
/// <param name="Moves">Coordinate notation separated by spaces, such as "e2e4 e7e5 e7e8q".</param>
/// <param name="Times">Null if they are not known.</param>
public sealed record FinishedMatch(
    string MatchId,
    int WhiteId,
    int BlackId,
    string Result,
    string Reason,
    string? StartFen,
    string Moves,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    MatchTimes? Times);

/// <summary>The clocks of a finished match, as <see cref="MatchRecord"/> keeps them.</summary>
public sealed record MatchTimes(int InitialSeconds, string MoveClocks, long WhiteMsLeft, long BlackMsLeft);
