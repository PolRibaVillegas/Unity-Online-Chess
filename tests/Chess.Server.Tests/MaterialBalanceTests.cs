using Chess.Core;
using ChessClient.Net;

namespace Chess.Server.Tests;

public class MaterialBalanceTests
{
    [Theory]
    // The start, and the same losses on both sides.
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", "", 0, "", 0)]
    [InlineData("rnb1kbnr/pppp1ppp/8/8/8/8/PPPP1PPP/RNB1KBNR w KQkq - 0 1", "", 0, "", 0)]
    // White lost three pawns and black one.
    [InlineData("rnbqkbnr/ppppppp1/8/8/8/8/PPPPP3/RNBQKBNR w KQkq - 0 1", "", 0, "pawn pawn", 2)]
    // A rook for a pawn.
    [InlineData("1nbqkbnr/pppppppp/8/8/8/8/PPPPPPP1/RNBQKBNR w KQk - 0 1", "rook", 4, "pawn", 0)]
    // Different pieces of the same value: both are shown, and nobody is ahead.
    [InlineData("rnbqk1nr/pppppppp/8/8/8/8/PPPPPPPP/R1BQKBNR w KQkq - 0 1", "bishop", 0, "knight", 0)]
    // White captured a knight, and then black a pawn: white's pieces are the same, but not its lead.
    [InlineData("r1bqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", "knight", 3, "", 0)]
    [InlineData("r1bqkbnr/pppppppp/8/8/8/8/PPPPPPP1/RNBQKBNR w KQkq - 0 1", "knight", 2, "pawn", 0)]
    // The position of the preview that was approved.
    [InlineData("r1b1k2r/pp3ppp/2n2n2/3Q4/8/2N5/P4PPP/R1B1KB1R b KQkq - 0 1", "bishop queen", 8, "pawn knight", 0)]
    // White promoted its last pawn.
    [InlineData("4k3/p7/8/8/8/8/8/Q3K3 b - - 0 1", "queen", 8, "pawn", 0)]
    public void ShowsOnlyTheDifference(string fen, string white, int whiteLead, string black, int blackLead)
    {
        var balance = new MaterialBalance(GameState.FromFen(fen).Board);

        Assert.Equal(white, string.Join(" ", balance.ExtraPieces(PlayerColor.White)));
        Assert.Equal(whiteLead, balance.Lead(PlayerColor.White));
        Assert.Equal(black, string.Join(" ", balance.ExtraPieces(PlayerColor.Black)));
        Assert.Equal(blackLead, balance.Lead(PlayerColor.Black));
    }
}
