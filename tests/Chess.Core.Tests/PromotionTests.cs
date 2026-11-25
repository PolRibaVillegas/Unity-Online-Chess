namespace Chess.Core.Tests;

public class PromotionTests
{
    private const string WhiteToPromote = "4k3/P7/8/8/8/8/8/4K3 w - - 0 1";

    [Fact]
    public void FourChoicesAreOffered()
    {
        var game = GameState.FromFen(WhiteToPromote);

        Assert.Equal(4, game.LegalMovesFrom(Square.Parse("a7")).Count);
        Assert.True(game.IsPromotion(Square.Parse("a7"), Square.Parse("a8")));
    }

    [Fact]
    public void DefaultsToQueen()
    {
        var game = GameState.FromFen(WhiteToPromote);

        game.Play("a7a8");

        Assert.Equal(StandardPieces.Queen, game.PieceAt("a8").Type);
        Assert.Equal(StandardPieces.Queen, game.History[0].Move.Promotion);
        Assert.Equal("a8=Q+", game.History[0].San);
    }

    [Theory]
    [InlineData('q')]
    [InlineData('r')]
    [InlineData('b')]
    [InlineData('n')]
    public void UsesTheChosenPiece(char letter)
    {
        var game = GameState.FromFen(WhiteToPromote);

        game.Play("a7a8" + letter);

        Assert.Equal(Variant.Standard.FindPieceType(letter), game.PieceAt("a8").Type);
        Assert.Null(game.PieceAt("a7"));
    }

    [Theory]
    [InlineData("a7a8k")]
    [InlineData("a7a8p")]
    [InlineData("e1e2q")]
    public void RejectsInvalidPromotions(string move)
    {
        var game = GameState.FromFen(WhiteToPromote);

        Assert.False(game.TryApply(TestHelpers.ParseMove(move)));
        Assert.Equal(WhiteToPromote, game.ToFen());
    }

    [Fact]
    public void PromotionWithCapture()
    {
        var game = GameState.FromFen("1n2k3/P7/8/8/8/8/8/4K3 w - - 0 1");

        game.Play("a7b8n");

        Assert.Equal(new Piece(StandardPieces.Knight, PlayerColor.White), game.PieceAt("b8"));
        Assert.Equal("axb8=N", game.History[0].San);
    }

    [Fact]
    public void BlackPromotesOnTheFirstRank()
    {
        var game = GameState.FromFen("4k3/8/8/8/8/8/p7/4K3 b - - 0 1");

        game.Play("a2a1");

        Assert.Equal(new Piece(StandardPieces.Queen, PlayerColor.Black), game.PieceAt("a1"));
        Assert.Equal("a1=Q+", game.History[0].San);
    }
}
