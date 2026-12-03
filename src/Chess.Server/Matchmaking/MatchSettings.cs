using Chess.Core;

namespace Chess.Server.Matchmaking;

/// <summary>How new matches are set up.</summary>
public sealed class MatchSettings
{
    /// <summary>A test position for every match, honored in Development only.</summary>
    public const string StartFenKey = "Match:StartFen";

    private MatchSettings(string? startFen, bool ignoredStartFen)
    {
        StartFen = startFen;
        IgnoredStartFen = ignoredStartFen;
    }

    /// <summary>Null for the normal starting position.</summary>
    public string? StartFen { get; }

    /// <summary>True if a test position was configured outside Development.</summary>
    public bool IgnoredStartFen { get; }

    /// <summary>Throws if the position would be used and is invalid or already finished.</summary>
    public static MatchSettings Create(string? startFen, bool isDevelopment)
    {
        if (string.IsNullOrWhiteSpace(startFen))
        {
            return new MatchSettings(null, false);
        }

        if (!isDevelopment)
        {
            return new MatchSettings(null, true);
        }

        string fen = startFen.Trim();
        GameState game;
        try
        {
            game = GameState.FromFen(fen);
        }
        catch (FormatException exception)
        {
            throw new InvalidOperationException($"{StartFenKey} is not a valid position. {exception.Message}", exception);
        }

        if (game.IsOver)
        {
            throw new InvalidOperationException($"{StartFenKey} is a finished game ({game.Status}).");
        }

        return new MatchSettings(fen, false);
    }
}
