namespace Chess.Core.Tests;

internal static class TestHelpers
{
    /// <summary>Parses coordinate notation: "e2e4" or "a7a8q". Standard 8x8 boards only.</summary>
    public static Move ParseMove(string text)
    {
        var from = Square.Parse(text.Substring(0, 2));
        var to = Square.Parse(text.Substring(2, 2));
        var promotion = text.Length > 4 ? Variant.Standard.FindPieceType(text[4]) : null;
        return new Move(from, to, promotion!);
    }

    public static void Play(this GameState game, params string[] moves)
    {
        foreach (string move in moves)
        {
            Assert.True(game.TryApply(ParseMove(move)), $"Move {move} was rejected in {game.ToFen()}");
        }
    }

    public static bool IsLegal(this GameState game, string move) => game.LegalMoves().Contains(ParseMove(move));

    public static Piece PieceAt(this GameState game, string square) => game.Board[Square.Parse(square)];
}
