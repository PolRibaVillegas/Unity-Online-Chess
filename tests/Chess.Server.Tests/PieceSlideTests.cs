using Chess.Core;
using ChessClient.Net;

namespace Chess.Server.Tests;

public class PieceSlideTests
{
    [Theory]
    [InlineData("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", "e2", "e4", null, "e2-e4")]
    // A capture, also of the same type.
    [InlineData("4k3/8/8/3p4/4P3/8/8/4K3 w - - 0 1", "e4", "d5", null, "e4-d5")]
    [InlineData("r3k3/8/8/8/8/8/8/R3K3 w - - 0 1", "a1", "a8", null, "a1-a8")]
    // En passant.
    [InlineData("4k3/8/8/3pP3/8/8/8/4K3 w - d6 0 1", "e5", "d6", null, "e5-d6")]
    // Castling on both sides, for both colors.
    [InlineData("r3k2r/8/8/8/8/8/8/R3K2R w KQkq - 0 1", "e1", "g1", null, "e1-g1 h1-f1")]
    [InlineData("r3k2r/8/8/8/8/8/8/R3K2R b KQkq - 0 1", "e8", "c8", null, "a8-d8 e8-c8")]
    // Promotion, without and with a capture.
    [InlineData("r3k3/1P6/8/8/8/8/8/4K3 w - - 0 1", "b7", "b8", "queen", "b7-b8")]
    [InlineData("r3k3/1P6/8/8/8/8/8/4K3 w - - 0 1", "b7", "a8", "rook", "b7-a8")]
    public void FindsThePiecesOfAMoveInBothDirections(
        string fen, string from, string to, string? promotion, string expected)
    {
        GameState before = GameState.FromFen(fen);
        GameState after = GameState.FromFen(fen);
        PieceType? type = after.Variant.PromotionTypes.SingleOrDefault(piece => piece.Id == promotion);
        Assert.True(after.TryApply(new Move(At(from), At(to), type)));

        Assert.Equal(expected, Describe(PieceSlide.Between(Pieces(before), after.Board)));

        string backwards = string.Join(" ", expected.Split(' ').Select(slide => slide[3..] + "-" + slide[..2]).Order());
        Assert.Equal(backwards, Describe(PieceSlide.Between(Pieces(after), before.Board)));
    }

    [Fact]
    public void TheSameBoardHasNoSlides()
    {
        GameState game = GameState.NewGame();

        Assert.Empty(PieceSlide.Between(Pieces(game), game.Board));
    }

    [Fact]
    public void NothingSlidesOntoAnEmptyBoard()
    {
        Assert.Empty(PieceSlide.Between(new Dictionary<Square, Piece>(), GameState.NewGame().Board));
    }

    private static Dictionary<Square, Piece> Pieces(GameState game) =>
        game.Board.Squares().Where(square => game.Board[square] != null)
            .ToDictionary(square => square, square => game.Board[square]);

    private static string Describe(IEnumerable<PieceSlide> slides) =>
        string.Join(" ", slides.Select(slide => slide.ToString()).Order());

    private static Square At(string name)
    {
        Assert.True(Square.TryParse(name, out Square square));
        return square;
    }
}
