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

    [Theory]
    // Instead of a black move, of a white one, of the first one, and after the end.
    [InlineData(1, "c7c5 g1f3 d7d6", "1. e4   e5\n(1... c5  2. Nf3  d6)\n2. Nf3   Nc6\n")]
    [InlineData(2, "b1c3 b8c6", "1. e4   e5\n2. Nf3\n(2. Nc3  Nc6)\n2...   Nc6\n")]
    [InlineData(0, "d2d4", "1. e4\n(1. d4)\n1...   e5\n2. Nf3   Nc6\n")]
    [InlineData(4, "f1b5 a7a6 b5a4", "1. e4   e5\n2. Nf3   Nc6\n(3. Bb5  a6  4. Ba4)\n")]
    public void ASideLineIsWrittenUnderTheMoveItReplaces(int ply, string moves, string expected)
    {
        var line = new MoveLine(moves: new[] { "e2e4", "e7e5", "g1f3", "b8c6" }.Select(Parse));
        line.GoToMainLine(ply);
        foreach (string move in moves.Split(' ')) Assert.True(line.TryMove(Parse(move)));

        string text = MoveListText.Write(line);
        Assert.Equal(expected, Regex.Replace(text, "<[^>]*>", ""));

        // Every link leads to its move.
        foreach (Match link in Regex.Matches(text, "<link=\"(\\w+)\">([^<]*)</link>"))
        {
            Assert.True(MoveListText.TryReadLinkId(link.Groups[1].Value, out int target, out bool inSideLine));
            if (inSideLine) line.GoToSideLine(target);
            else line.GoToMainLine(target);
            Assert.Equal(link.Groups[2].Value, line.Position.History[^1].San);
        }
    }

    [Fact]
    public void ASideLineAfterAWhiteMoveAtTheEndStartsOnANewLine()
    {
        var line = new MoveLine(moves: new[] { Parse("e2e4") });
        Assert.True(line.TryMove(Parse("e7e5")));

        Assert.Equal("1. e4\n(1... e5)\n", Regex.Replace(MoveListText.Write(line), "<[^>]*>", ""));
    }

    [Fact]
    public void WithoutASideLineTheTextIsTheSame()
    {
        var line = new MoveLine(
            startFen: "4k3/8/8/8/8/8/8/R3K3 b - - 0 12", moves: new[] { Parse("e8e7"), Parse("a1a7") });

        Assert.Equal(MoveListText.Write(line.MainLine, 12), MoveListText.Write(line));
    }

    private static Move Parse(string move) => new(Square.Parse(move[..2]), Square.Parse(move[2..]));

    private static IReadOnlyList<MoveRecord> Play(string fen, string moves)
    {
        GameState game = GameState.FromFen(fen);
        foreach (string move in moves.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            Assert.True(game.TryApply(Parse(move)));

        return game.History;
    }
}
