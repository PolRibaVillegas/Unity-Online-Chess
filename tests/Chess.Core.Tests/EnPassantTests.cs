namespace Chess.Core.Tests;

public class EnPassantTests
{
    [Fact]
    public void CaptureRemovesThePawnThatPassed()
    {
        var game = GameState.NewGame();
        game.Play("e2e4", "a7a6", "e4e5", "d7d5");

        game.Play("e5d6");

        Assert.Null(game.PieceAt("d5"));
        Assert.Equal(new Piece(StandardPieces.Pawn, PlayerColor.White), game.PieceAt("d6"));
        Assert.Equal("exd6", game.History[^1].San);
        Assert.Equal(new Piece(StandardPieces.Pawn, PlayerColor.Black), game.History[^1].Captured);
    }

    [Fact]
    public void RightExpiresAfterOneMove()
    {
        var game = GameState.NewGame();
        game.Play("e2e4", "a7a6", "e4e5", "d7d5");

        game.Play("b1c3", "a6a5");

        Assert.False(game.IsLegal("e5d6"));
    }

    [Fact]
    public void IllegalWhenItWouldDiscoverCheckAlongTheRank()
    {
        // Both pawns leave the fifth rank, which would open the h5 rook onto the a5 king.
        var game = GameState.FromFen("8/8/8/KPp4r/8/8/8/7k w - c6 0 2");

        Assert.False(game.IsLegal("b5c6"));
        Assert.True(game.IsLegal("b5b6"));
    }

    [Fact]
    public void CanCaptureThePawnThatGivesCheck()
    {
        var game = GameState.FromFen("8/8/8/2k5/3Pp3/8/8/4K3 b - d3 0 1");

        Assert.True(game.IsCheck);
        Assert.True(game.IsLegal("e4d3"));
    }
}
