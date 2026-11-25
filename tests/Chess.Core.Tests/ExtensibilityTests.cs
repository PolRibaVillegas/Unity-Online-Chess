using Chess.Core.Movement;
using Chess.Core.Rules;

namespace Chess.Core.Tests;

/// <summary>Shows that a new piece and board size need no engine changes.</summary>
public class ExtensibilityTests
{
    [Fact]
    public void CustomPieceOnACustomBoard()
    {
        var camel = new PieceType(
            "camel", 'C', new IMovementRule[] { new LeaperRule(new Offset(1, 3), new Offset(3, 1)) });

        var variant = new Variant(
            "camel-test",
            width: 10,
            height: 6,
            startFen: "4k5/10/10/10/10/C3K5 w - - 0 1",
            pieceTypes: new[] { StandardPieces.King, camel },
            promotionTypes: new[] { camel },
            defaultPromotion: camel,
            castlings: Array.Empty<CastlingDefinition>(),
            materialRule: new StandardMaterialRule(),
            halfmoveDrawLimit: 100,
            repetitionDrawCount: 3);

        var game = GameState.NewGame(variant);

        var targets = game.LegalMovesFrom(Square.Parse("a1")).Select(m => m.To.ToString()).OrderBy(s => s);
        Assert.Equal(new[] { "b4", "d2" }, targets);
        Assert.Equal(variant.StartFen, game.ToFen());
    }
}
