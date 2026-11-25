namespace Chess.Core.Tests;

public class GameStatusTests
{
    [Fact]
    public void NewGameIsOngoing()
    {
        var game = GameState.NewGame();

        Assert.Equal(GameStatus.Ongoing, game.Status);
        Assert.Equal(PlayerColor.White, game.SideToMove);
        Assert.Equal(20, game.LegalMoves().Count);
        Assert.Null(game.Winner);
        Assert.False(game.IsCheck);
    }

    [Fact]
    public void FoolsMateIsCheckmate()
    {
        var game = GameState.NewGame();

        game.Play("f2f3", "e7e5", "g2g4", "d8h4");

        Assert.Equal(GameStatus.Checkmate, game.Status);
        Assert.Equal(PlayerColor.Black, game.Winner);
        Assert.Equal(Square.Parse("e1"), game.CheckedSquare);
        Assert.Equal("Qh4#", game.History[^1].San);
        Assert.Empty(game.LegalMoves());
        Assert.False(game.TryApply(TestHelpers.ParseMove("a2a3")));
    }

    [Fact]
    public void Stalemate()
    {
        var game = GameState.FromFen("7k/5Q2/6K1/8/8/8/8/8 b - - 0 1");

        Assert.Equal(GameStatus.Stalemate, game.Status);
        Assert.False(game.IsCheck);
        Assert.Null(game.Winner);
    }

    [Fact]
    public void PinnedPieceCannotMove()
    {
        var game = GameState.FromFen("4r1k1/8/8/8/8/8/4B3/4K3 w - - 0 1");

        Assert.Empty(game.LegalMovesFrom(Square.Parse("e2")));
    }

    [Theory]
    [InlineData("e2e5")] // too far
    [InlineData("e7e5")] // not your turn
    [InlineData("e4e5")] // empty square
    [InlineData("d1d2")] // own piece in the way
    public void IllegalMoveChangesNothing(string move)
    {
        var game = GameState.NewGame();
        string before = game.ToFen();

        Assert.False(game.TryApply(TestHelpers.ParseMove(move)));

        Assert.Equal(before, game.ToFen());
        Assert.Empty(game.History);
    }

    [Fact]
    public void OffBoardMoveIsRejectedWithoutThrowing()
    {
        var game = GameState.NewGame();

        Assert.False(game.TryApply(new Move(new Square(-1, 99), new Square(8, 8))));
    }
}
