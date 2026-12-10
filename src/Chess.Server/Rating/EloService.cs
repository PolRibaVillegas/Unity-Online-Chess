using Chess.Protocol.Messages;

namespace Chess.Server.Rating;

/// <summary>Both players' ratings after a game.</summary>
public readonly record struct EloUpdate(int WhiteAfter, int BlackAfter);

/// <summary>
/// The standard Elo formula with K = 32. The expected score is E = 1 / (1 + 10^((Rb - Ra) / 400)),
/// and the new rating is R' = R + K × (S - E), where S is 1 for a win, 0.5 for a draw and 0 for a loss.
/// Both players are computed from the ratings they had before the game, and the new ratings are
/// rounded to the nearest integer.
/// </summary>
public static class EloService
{
    public const int K = 32;

    /// <summary>The score a player with <paramref name="rating"/> is expected to make against <paramref name="opponentRating"/>, from 0 to 1.</summary>
    public static double ExpectedScore(int rating, int opponentRating)
    {
        return 1.0 / (1.0 + Math.Pow(10.0, (opponentRating - rating) / 400.0));
    }

    /// <summary>
    /// The new ratings for a game between ratings <paramref name="whiteBefore"/> and <paramref name="blackBefore"/>.
    /// <paramref name="result"/> is one of <see cref="GameResults"/>.
    /// </summary>
    public static EloUpdate Update(int whiteBefore, int blackBefore, string result)
    {
        double whiteScore = result switch
        {
            GameResults.White => 1.0,
            GameResults.Draw => 0.5,
            GameResults.Black => 0.0,
            _ => throw new ArgumentException($"Unknown result \"{result}\".", nameof(result))
        };

        return new EloUpdate(
            NewRating(whiteBefore, blackBefore, whiteScore),
            NewRating(blackBefore, whiteBefore, 1.0 - whiteScore));
    }

    private static int NewRating(int rating, int opponentRating, double score)
    {
        double change = K * (score - ExpectedScore(rating, opponentRating));
        return (int)Math.Round(rating + change, MidpointRounding.AwayFromZero);
    }
}
