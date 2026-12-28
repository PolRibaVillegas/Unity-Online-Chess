using System.Text.RegularExpressions;
using Chess.Core;
using ChessClient.Net;

namespace Chess.Server.Tests;

public class MoveListTextTests
{
    [Theory]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", 1, "", "")]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", 1, "e2e4 e7e5 g1f3", "1. e4   e5\n2. Nf3")]
    [InlineData("4k3/8/8/8/8/8/8/R3K3 b - - 0 12", 12, "e8e7 a1a7", "12...   Ke7\n13. Ra7+")]
    public void MovesAreWrittenInNumberedPairs(string fen, int firstNumber, string moves, string expected)
    {
        string text = MoveListText.Write(Play(fen, moves), firstNumber);

        Assert.Equal(expected, Regex.Replace(text, "<[^>]*>", ""));
    }

    [Fact]
    public void EveryMoveIsALinkWithItsPly()
    {
        IReadOnlyList<MoveRecord> moves = Play(Variant.Standard.StartFen, "e2e4 e7e5 g1f3");

        IEnumerable<string> links = Regex.Matches(MoveListText.Write(moves, 1), "<link=\"(\\d+)\">([^<]*)</link>")
            .Select(link => link.Groups[1].Value + ":" + link.Groups[2].Value);

        Assert.Equal(new[] { "1:e4", "2:e5", "3:Nf3" }, links);
    }

    private static IReadOnlyList<MoveRecord> Play(string fen, string moves)
    {
        GameState game = GameState.FromFen(fen);
        foreach (string move in moves.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            Assert.True(game.TryApply(new Move(Square.Parse(move[..2]), Square.Parse(move[2..]))));

        return game.History;
    }
}
