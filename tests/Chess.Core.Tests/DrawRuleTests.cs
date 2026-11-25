namespace Chess.Core.Tests;

public class DrawRuleTests
{
    private static readonly string[] KnightShuffle = { "g1f3", "g8f6", "f3g1", "f6g8" };

    [Fact]
    public void ThirdOccurrenceIsADraw()
    {
        var game = GameState.NewGame();
        game.Play(KnightShuffle);
        game.Play("g1f3", "g8f6", "f3g1");
        Assert.Equal(GameStatus.Ongoing, game.Status);

        game.Play("f6g8");

        Assert.Equal(GameStatus.DrawByRepetition, game.Status);
        Assert.Null(game.Winner);
        Assert.Empty(game.LegalMoves());
    }

    [Fact]
    public void ImpossibleEnPassantDoesNotMakeAPositionDifferent()
    {
        var game = GameState.NewGame();
        game.Play("e2e4"); // sets an en passant square that no black pawn can use

        game.Play("g8f6", "g1f3", "f6g8", "f3g1");
        game.Play("g8f6", "g1f3", "f6g8", "f3g1");

        Assert.Equal(GameStatus.DrawByRepetition, game.Status);
    }

    [Fact]
    public void PossibleEnPassantMakesAPositionDifferent()
    {
        string[] kingShuffle = { "e8d8", "e1d1", "d8e8", "d1e1" };
        var game = GameState.FromFen("4k3/8/8/8/3p4/8/4P3/4K3 w - - 0 1");
        game.Play("e2e4"); // d4xe3 is possible only now

        // Same moves as in the test above, which is a draw at this point.
        game.Play(kingShuffle);
        game.Play(kingShuffle);
        Assert.Equal(GameStatus.Ongoing, game.Status);

        // The position after e8d8 now occurs for the third time.
        game.Play("e8d8");
        Assert.Equal(GameStatus.DrawByRepetition, game.Status);
    }

    [Fact]
    public void LostCastlingRightsMakeAPositionDifferent()
    {
        string[] rookShuffle = { "h1g1", "h8g8", "g1h1", "g8h8" };
        var game = GameState.FromFen("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1");

        // The pieces return to the start twice, but the first time had more castling rights.
        game.Play(rookShuffle);
        game.Play("h1g1");
        Assert.Equal(GameStatus.Ongoing, game.Status);

        // The position after both h-rooks first left home now occurs for the third time.
        game.Play("h8g8", "g1h1", "g8h8", "h1g1", "h8g8");
        Assert.Equal(GameStatus.DrawByRepetition, game.Status);
        Assert.Equal(10, game.History.Count);
    }

    [Fact]
    public void FiftyMoveRule()
    {
        var game = GameState.FromFen("4k3/8/8/8/8/8/8/R3K3 w - - 99 80");
        Assert.Equal(GameStatus.Ongoing, game.Status);

        game.Play("a1a2");

        Assert.Equal(GameStatus.DrawByFiftyMoveRule, game.Status);
    }

    [Fact]
    public void PawnMoveResetsTheFiftyMoveCounter()
    {
        var game = GameState.FromFen("4k3/8/8/8/8/8/P7/4K3 w - - 99 80");

        game.Play("a2a3");

        Assert.Equal(0, game.HalfmoveClock);
        Assert.Equal(GameStatus.Ongoing, game.Status);
    }

    [Fact]
    public void CaptureResetsTheFiftyMoveCounter()
    {
        var game = GameState.FromFen("r3k3/8/8/8/8/8/8/R3K3 w - - 99 80");

        game.Play("a1a8");

        Assert.Equal(0, game.HalfmoveClock);
        Assert.Equal(GameStatus.Ongoing, game.Status);
    }

    [Fact]
    public void CheckmateBeatsTheFiftyMoveRule()
    {
        var game = GameState.FromFen("6k1/5ppp/8/8/8/8/8/R5K1 w - - 99 80");

        game.Play("a1a8");

        Assert.Equal(GameStatus.Checkmate, game.Status);
    }

    [Theory]
    [InlineData("4k3/8/8/8/8/8/8/4K3 w - - 0 1")]      // K v K
    [InlineData("4k3/8/8/8/8/8/8/2B1K3 w - - 0 1")]    // K+B v K
    [InlineData("4k3/8/8/8/8/8/8/1N2K3 w - - 0 1")]    // K+N v K
    [InlineData("4kb2/8/8/8/8/8/8/2B1K3 w - - 0 1")]   // bishops on the same square color
    public void InsufficientMaterialIsADraw(string fen)
    {
        Assert.Equal(GameStatus.DrawByInsufficientMaterial, GameState.FromFen(fen).Status);
    }

    [Theory]
    [InlineData("2b1k3/8/8/8/8/8/8/2B1K3 w - - 0 1")]  // bishops on opposite square colors
    [InlineData("4k3/8/8/8/8/8/8/1N2K1N1 w - - 0 1")]  // two knights
    [InlineData("1n2k3/8/8/8/8/8/8/1N2K3 w - - 0 1")]  // knight against knight
    [InlineData("4k3/8/8/8/8/8/P7/4K3 w - - 0 1")]     // pawn
    [InlineData("4k3/8/8/8/8/8/8/R3K3 w - - 0 1")]     // rook
    [InlineData("4k3/8/8/8/8/8/8/3QK3 w - - 0 1")]     // queen
    public void SufficientMaterialPlaysOn(string fen)
    {
        Assert.Equal(GameStatus.Ongoing, GameState.FromFen(fen).Status);
    }

    [Fact]
    public void CapturingTheLastMatingPieceEndsTheGame()
    {
        var game = GameState.FromFen("4k3/8/8/8/8/8/3q4/4K3 w - - 0 1");

        game.Play("e1d2");

        Assert.Equal(GameStatus.DrawByInsufficientMaterial, game.Status);
    }

    // These answers drive the timeout rule on the server.
    [Theory]
    [InlineData("3qk3/8/8/8/8/8/8/4K3 w - - 0 1", false, true)]    // lone king v queen
    [InlineData("3qk3/8/8/8/8/8/8/1N2K3 w - - 0 1", false, true)]  // knight v queen
    [InlineData("4k3/p7/8/8/8/8/8/1N2K3 w - - 0 1", true, true)]   // knight v pawn
    [InlineData("1n2k3/8/8/8/8/8/8/2B1K3 w - - 0 1", true, true)]  // bishop v knight
    [InlineData("3rk3/8/8/8/8/8/8/2B1K3 w - - 0 1", false, true)]  // bishop v rook
    public void CanPossiblyCheckmate(string fen, bool white, bool black)
    {
        var game = GameState.FromFen(fen);

        Assert.Equal(white, game.CanPossiblyCheckmate(PlayerColor.White));
        Assert.Equal(black, game.CanPossiblyCheckmate(PlayerColor.Black));
    }
}
