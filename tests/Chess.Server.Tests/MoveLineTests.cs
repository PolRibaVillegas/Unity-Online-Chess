using Chess.Core;
using Chess.Core.Movement;
using Chess.Core.Rules;
using ChessClient.Net;

namespace Chess.Server.Tests;

public class MoveLineTests
{
    // 1. e4 e5 2. Nf3 Nc6
    private readonly MoveLine _line = Game("e2e4", "e7e5", "g1f3", "b8c6");

    [Fact]
    public void AGameOpensAtItsEnd()
    {
        AssertAt("e4 e5 Nf3 Nc6", inSideLine: false);
        Assert.True(_line.CanGoBack);
        Assert.False(_line.CanGoForward);
        Assert.Empty(_line.SideLine);
    }

    [Fact]
    public void TheButtonsStepThroughTheGame()
    {
        _line.GoToStart();
        AssertAt("", inSideLine: false);
        Assert.Equal(Variant.Standard.StartFen, _line.Position.ToFen());
        Assert.False(_line.CanGoBack);
        Assert.True(_line.CanGoForward);

        _line.GoBack();
        AssertAt("", inSideLine: false);

        _line.GoForward();
        AssertAt("e4", inSideLine: false);

        _line.GoToEnd();
        AssertAt("e4 e5 Nf3 Nc6", inSideLine: false);

        _line.GoForward();
        AssertAt("e4 e5 Nf3 Nc6", inSideLine: false);

        _line.GoBack();
        AssertAt("e4 e5 Nf3", inSideLine: false);
    }

    [Fact]
    public void EveryPositionIsTheOneOfTheGame()
    {
        for (int ply = 1; ply <= 4; ply++)
        {
            _line.GoToMainLine(ply);
            Assert.Equal(ply, _line.Ply);
            Assert.Equal(_line.MainLine[ply - 1].FenAfter, _line.Position.ToFen());
        }
    }

    [Fact]
    public void PlayingTheMoveOfTheGameOnlyGoesForward()
    {
        _line.GoToMainLine(1);
        Play("e7e5");

        AssertAt("e4 e5", inSideLine: false);
        Assert.Empty(_line.SideLine);
    }

    [Fact]
    public void AnotherMoveStartsASideLineAndTheGameStays()
    {
        _line.GoToMainLine(1);
        Play("c7c5", "g1f3", "d7d6");

        AssertAt("e4 c5 Nf3 d6", inSideLine: true);
        Assert.Equal(1, _line.SideLineStart);
        Assert.Equal("c5 Nf3 d6", Moves(_line.SideLine));
        Assert.Equal("e4 e5 Nf3 Nc6", Moves(_line.MainLine));
    }

    [Fact]
    public void TheButtonsStayInTheSideLineUntilItsFirstMoveIsTakenBack()
    {
        _line.GoToMainLine(1);
        Play("c7c5", "g1f3");

        _line.GoBack();
        AssertAt("e4 c5", inSideLine: true);
        _line.GoForward();
        AssertAt("e4 c5 Nf3", inSideLine: true);
        Assert.False(_line.CanGoForward);
        _line.GoToSideLine(2);
        _line.GoToEnd();
        AssertAt("e4 c5 Nf3", inSideLine: true);

        _line.GoToSideLine(2);
        _line.GoBack();
        AssertAt("e4", inSideLine: false);
        _line.GoForward();
        AssertAt("e4 e5", inSideLine: false);
        _line.GoToEnd();
        AssertAt("e4 e5 Nf3 Nc6", inSideLine: false);
    }

    [Fact]
    public void StartLeavesTheSideLineWhichIsKept()
    {
        _line.GoToMainLine(1);
        Play("c7c5", "g1f3");

        _line.GoToStart();
        AssertAt("", inSideLine: false);
        Assert.Equal("c5 Nf3", Moves(_line.SideLine));

        _line.GoToSideLine(3);
        AssertAt("e4 c5 Nf3", inSideLine: true);
    }

    [Fact]
    public void AnotherMoveInTheSideLineReplacesOnlyItsRest()
    {
        _line.GoToMainLine(1);
        Play("c7c5", "g1f3", "d7d6");

        _line.GoToSideLine(2);
        Play("b1c3");

        AssertAt("e4 c5 Nc3", inSideLine: true);
        Assert.Equal("c5 Nc3", Moves(_line.SideLine));
        Assert.Equal(1, _line.SideLineStart);
    }

    [Fact]
    public void PlayingTheNextMoveOfTheSideLineKeepsItsRest()
    {
        _line.GoToMainLine(1);
        Play("c7c5", "g1f3", "d7d6");

        // Also from the game, where the side line leaves it.
        _line.GoToMainLine(1);
        Play("c7c5");
        AssertAt("e4 c5", inSideLine: true);
        Play("g1f3");
        AssertAt("e4 c5 Nf3", inSideLine: true);
        Assert.Equal("c5 Nf3 d6", Moves(_line.SideLine));
    }

    [Theory]
    [InlineData(1, "e7e6", "e6")]
    [InlineData(2, "f1c4", "Bc4")]
    // The first move of the old side line, but at another point of the game.
    [InlineData(3, "c7c5", "c5")]
    public void AnotherSideLineReplacesTheOldOne(int ply, string move, string expected)
    {
        _line.GoToMainLine(1);
        Play("c7c5", "g1f3");

        _line.GoToMainLine(ply);
        Play(move);

        Assert.True(_line.IsInSideLine);
        Assert.Equal(ply, _line.SideLineStart);
        Assert.Equal(expected, Moves(_line.SideLine));
        Assert.Equal("e4 e5 Nf3 Nc6", Moves(_line.MainLine));
    }

    [Fact]
    public void AMoveAfterTheEndOfAGameIsASideLine()
    {
        Play("f1b5", "a7a6");

        AssertAt("e4 e5 Nf3 Nc6 Bb5 a6", inSideLine: true);
        Assert.Equal(4, _line.SideLineStart);
        Assert.Equal("e4 e5 Nf3 Nc6", Moves(_line.MainLine));
    }

    [Fact]
    public void OnAnAnalysisBoardAMoveAtTheEndBecomesTheMainLine()
    {
        var line = new MoveLine(extendsMain: true);
        Play(line, "e2e4", "e7e5");
        Assert.Equal("e4 e5", Moves(line.MainLine));
        Assert.False(line.IsInSideLine);

        line.GoBack();
        Play(line, "c7c5");
        Assert.True(line.IsInSideLine);
        Assert.Equal("e4 e5", Moves(line.MainLine));

        // The side line stays when the main line grows.
        line.GoToMainLine(2);
        Play(line, "g1f3");
        Assert.False(line.IsInSideLine);
        Assert.Equal("e4 e5 Nf3", Moves(line.MainLine));
        Assert.Equal("c5", Moves(line.SideLine));
    }

    [Fact]
    public void ClearingAnAnalysisBoardRemovesAllItsMoves()
    {
        var line = new MoveLine(extendsMain: true);
        Play(line, "e2e4", "e7e5");
        line.GoBack();
        Play(line, "c7c5");

        line.Clear();
        Assert.Empty(line.MainLine);
        Assert.Empty(line.SideLine);
        Assert.Equal(0, line.Ply);
        Assert.False(line.IsInSideLine);
        Assert.Equal(Variant.Standard.StartFen, line.Position.ToFen());

        Play(line, "d2d4");
        Assert.Equal("d4", Moves(line.MainLine));
    }

    [Fact]
    public void AFinishedGameCannotBeCleared()
    {
        Assert.Throws<InvalidOperationException>(() => _line.Clear());
        Assert.Equal("e4 e5 Nf3 Nc6", Moves(_line.MainLine));
    }

    [Fact]
    public void AnIllegalMoveChangesNothing()
    {
        _line.GoToMainLine(1);

        Assert.False(_line.TryMove(Parse("e7e4")));
        AssertAt("e4", inSideLine: false);
        Assert.Empty(_line.SideLine);
    }

    [Fact]
    public void NothingCanBePlayedAfterCheckmate()
    {
        MoveLine line = Game("f2f3", "e7e5", "g2g4", "d8h4");

        Assert.Equal(GameStatus.Checkmate, line.Position.Status);
        Assert.False(line.TryMove(Parse("a2a3")));

        line.GoBack();
        Play(line, "d7d5");
        Assert.True(line.IsInSideLine);
    }

    [Fact]
    public void RepetitionsAreCountedInEveryPosition()
    {
        MoveLine line = Game("g1f3", "g8f6", "f3g1", "f6g8", "g1f3", "g8f6", "f3g1", "f6g8");
        Assert.Equal(GameStatus.DrawByRepetition, line.Position.Status);

        line.GoBack();
        Assert.Equal(GameStatus.Ongoing, line.Position.Status);
        line.GoForward();
        Assert.Equal(GameStatus.DrawByRepetition, line.Position.Status);

        // The game counts for its side line too.
        line.GoToMainLine(6);
        Play(line, "h2h3", "h7h6");
        Assert.Equal(GameStatus.Ongoing, line.Position.Status);
    }

    [Fact]
    public void PromotionsAreComparedWithTheirPiece()
    {
        var line = new MoveLine(
            startFen: "4k3/P7/8/8/8/8/8/4K3 w - - 0 7", moves: new[] { new Move(Square.Parse("a7"), Square.Parse("a8")) });
        Assert.Equal(7, line.FirstMoveNumber);

        line.GoToStart();
        Assert.True(line.TryMove(Parse("a7a8", StandardPieces.Queen)));
        Assert.False(line.IsInSideLine);

        line.GoToStart();
        Assert.True(line.TryMove(Parse("a7a8", StandardPieces.Rook)));
        Assert.True(line.IsInSideLine);
        Assert.Equal("a8=R+", Moves(line.SideLine));
    }

    [Fact]
    public void WrongMovesAndPliesAreRefused()
    {
        Assert.Throws<ArgumentException>(() => Game("e2e4", "e2e4"));
        Assert.Throws<ArgumentOutOfRangeException>(() => _line.GoToMainLine(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _line.GoToMainLine(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => _line.GoToSideLine(1));

        _line.GoToMainLine(1);
        Play("c7c5");
        Assert.Throws<ArgumentOutOfRangeException>(() => _line.GoToSideLine(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => _line.GoToSideLine(3));
    }

    [Fact]
    public void WorksWithAVariantThatIsNotStandardChess()
    {
        var camel = new PieceType(
            "camel", 'C', new IMovementRule[] { new LeaperRule(new Offset(1, 3), new Offset(3, 1), new Offset(1, -3)) });
        var variant = new Variant(
            "camel-test", width: 10, height: 6, startFen: "4k5/10/10/10/10/C3K5 w - - 0 1",
            pieceTypes: new[] { StandardPieces.King, camel }, promotionTypes: new[] { camel },
            defaultPromotion: camel, castlings: Array.Empty<CastlingDefinition>(),
            materialRule: new StandardMaterialRule(), halfmoveDrawLimit: 100, repetitionDrawCount: 3);

        var line = new MoveLine(variant, moves: new[] { Parse("a1b4"), Parse("e6f6"), Parse("b4c1") });
        Assert.Equal(10, line.Position.Board.Width);

        line.GoToMainLine(2);
        Play(line, "b4e5", "f6e5");
        Assert.True(line.IsInSideLine);
        Assert.Equal(camel, line.SideLine[1].Captured?.Type);

        line.GoToMainLine(3);
        Assert.Equal(camel, line.Position.Board[Square.Parse("c1")]?.Type);
        Assert.Equal(line.MainLine[2].FenAfter, line.Position.ToFen());

        line.GoToStart();
        Assert.Equal(variant.StartFen, line.Position.ToFen());
    }

    private void AssertAt(string moves, bool inSideLine)
    {
        Assert.Equal(moves, Moves(_line.Position.History));
        Assert.Equal(_line.Position.History.Count, _line.Ply);
        Assert.Equal(inSideLine, _line.IsInSideLine);
    }

    private void Play(params string[] moves) => Play(_line, moves);

    private static void Play(MoveLine line, params string[] moves)
    {
        foreach (string move in moves) Assert.True(line.TryMove(Parse(move)), move);
    }

    private static MoveLine Game(params string[] moves) => new(moves: moves.Select(move => Parse(move)));

    private static string Moves(IEnumerable<MoveRecord> records) => string.Join(" ", records.Select(record => record.San));

    private static Move Parse(string move, PieceType? promotion = null) =>
        new(Square.Parse(move[..2]), Square.Parse(move[2..]), promotion);
}
