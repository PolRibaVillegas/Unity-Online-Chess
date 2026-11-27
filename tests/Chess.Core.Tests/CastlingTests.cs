namespace Chess.Core.Tests;

public class CastlingTests
{
    private const string BothSidesReady = "r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1";

    [Fact]
    public void KingsideCastlingMovesTheRook()
    {
        var game = GameState.FromFen(BothSidesReady);

        game.Play("e1g1");

        Assert.Equal(StandardPieces.King, game.PieceAt("g1").Type);
        Assert.Equal(StandardPieces.Rook, game.PieceAt("f1").Type);
        Assert.Null(game.PieceAt("e1"));
        Assert.Null(game.PieceAt("h1"));
        Assert.Equal("O-O", game.History[0].San);
        Assert.Equal("r3k2r/8/8/8/8/8/8/R4RK1 b kq - 1 1", game.ToFen());
    }

    [Fact]
    public void QueensideCastlingMovesTheRook()
    {
        var game = GameState.FromFen(BothSidesReady);

        game.Play("e1c1");

        Assert.Equal("r3k2r/8/8/8/8/8/8/2KR3R b kq - 1 1", game.ToFen());
        Assert.Equal("O-O-O", game.History[0].San);
        // The rook that arrived on d1 now covers d8, so black cannot castle queenside.
        Assert.False(game.IsLegal("e8c8"));
        Assert.True(game.IsLegal("e8g8"));
    }

    [Theory]
    // Through check: a rook covers f1.
    [InlineData("4kr2/8/8/8/8/8/8/R3K2R w KQ - 0 1", false, true)]
    // Into check: a rook covers g1.
    [InlineData("1k4r1/8/8/8/8/8/8/R3K2R w KQ - 0 1", false, true)]
    // Out of check: a rook covers e1.
    [InlineData("4r1k1/8/8/8/8/8/8/R3K2R w KQ - 0 1", false, false)]
    // Through check on the queenside: a rook covers d1.
    [InlineData("3r2k1/8/8/8/8/8/8/R3K2R w KQ - 0 1", true, false)]
    // Only the rook crosses b1, so an attack on it does not matter.
    [InlineData("1r4k1/8/8/8/8/8/8/R3K2R w KQ - 0 1", true, true)]
    // A piece on b1 blocks the queenside.
    [InlineData("4k3/8/8/8/8/8/8/RN2K2R w KQ - 0 1", true, false)]
    // No rights, no castling.
    [InlineData("4k3/8/8/8/8/8/8/R3K2R w - - 0 1", false, false)]
    public void CastlingConditions(string fen, bool kingside, bool queenside)
    {
        var game = GameState.FromFen(fen);

        Assert.Equal(kingside, game.IsLegal("e1g1"));
        Assert.Equal(queenside, game.IsLegal("e1c1"));
    }

    [Fact]
    public void MovingTheKingRemovesBothRightsForGood()
    {
        var game = GameState.FromFen(BothSidesReady);

        game.Play("e1e2", "e8e7", "e2e1", "e7e8");

        Assert.False(game.IsLegal("e1g1"));
        Assert.False(game.IsLegal("e1c1"));
        Assert.Contains(" w - - ", game.ToFen());
    }

    [Fact]
    public void MovingARookRemovesOnlyThatSide()
    {
        var game = GameState.FromFen(BothSidesReady);

        game.Play("h1h2", "e8d8", "h2h1", "d8e8");

        Assert.False(game.IsLegal("e1g1"));
        Assert.True(game.IsLegal("e1c1"));
    }

    [Fact]
    public void CapturingARookRemovesTheRight()
    {
        var game = GameState.FromFen(BothSidesReady);

        game.Play("a1a8");

        Assert.Contains(" b Kk - ", game.ToFen());
    }
}
