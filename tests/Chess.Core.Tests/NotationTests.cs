namespace Chess.Core.Tests;

public class NotationTests
{
    [Theory]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1")]
    [InlineData("rnbqkbnr/pppp1ppp/8/4p3/4P3/8/PPPP1PPP/RNBQKBNR w KQkq e6 0 2")]
    [InlineData("r3k2r/8/8/8/8/8/8/R3K2R b Kq - 12 34")]
    public void FenRoundTrips(string fen)
    {
        Assert.Equal(fen, GameState.FromFen(fen).ToFen());
    }

    [Fact]
    public void FenIsUpdatedAfterMoves()
    {
        var game = GameState.NewGame();

        game.Play("e2e4");

        Assert.Equal("rnbqkbnr/pppppppp/8/8/4P3/8/PPPP1PPP/RNBQKBNR b KQkq e3 0 1", game.ToFen());
        Assert.Equal(game.ToFen(), game.History[0].FenAfter);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("8/8/8/8/8/8/8/8 w - - 0 1")]                       // no kings
    [InlineData("4k3/8/8/8/8/8/8/3KK3 w - - 0 1")]                  // two white kings
    [InlineData("4k3/8/8/8/8/8/4K3 w - - 0 1")]                     // missing rank
    [InlineData("4k3/9/8/8/8/8/8/4K3 w - - 0 1")]                   // rank too long
    [InlineData("4k3/7/8/8/8/8/8/4K3 w - - 0 1")]                   // rank too short
    [InlineData("4k3/8/8/8/8/8/8/4K2X w - - 0 1")]                  // unknown piece
    [InlineData("4k2P/8/8/8/8/8/8/4K3 w - - 0 1")]                  // pawn on the last rank
    [InlineData("4k3/8/8/8/8/8/8/4K3 x - - 0 1")]                   // bad side to move
    [InlineData("4k3/8/8/8/8/8/8/4K3 w K - 0 1")]                   // castling without a rook
    [InlineData("4k3/8/8/8/8/8/8/4K3 w - e6 0 1")]                  // en passant without a pawn
    [InlineData("4k3/8/8/8/8/8/8/4K3 w - - -1 1")]                  // negative clock
    [InlineData("4k3/8/8/8/8/8/8/4K3 w - - 0 0")]                   // move number zero
    [InlineData("4k3/4R3/8/8/8/8/8/4K3 w - - 0 1")]                 // side not moving is in check
    public void InvalidFenThrows(string fen)
    {
        Assert.Throws<FormatException>(() => GameState.FromFen(fen));
    }

    [Theory]
    [InlineData("4k3/8/8/8/8/8/8/1N2KN2 w - - 0 1", "b1d2", "Nbd2")]
    [InlineData("4k3/8/8/R7/8/8/8/R3K3 w - - 0 1", "a1a3", "R1a3")]
    [InlineData("4k3/8/8/8/8/Q7/8/Q1Q4K w - - 0 1", "a1b2", "Qa1b2")]
    // The c3 knight is pinned, so the move is not ambiguous.
    [InlineData("4k3/8/8/8/1b6/2N5/8/4K1N1 w - - 0 1", "g1e2", "Ne2")]
    public void SanDisambiguation(string fen, string move, string expected)
    {
        var game = GameState.FromFen(fen);

        game.Play(move);

        Assert.Equal(expected, game.History[0].San);
    }

    [Fact]
    public void MoveAndSquareText()
    {
        Assert.Equal("e2e4", TestHelpers.ParseMove("e2e4").ToString());
        Assert.Equal("a7a8n", TestHelpers.ParseMove("a7a8n").ToString());
        Assert.False(Square.TryParse("e0", out _));
        Assert.False(Square.TryParse("4e", out _));
    }
}
