using System.Collections.Generic;
using Chess.Core.Movement;

namespace Chess.Core
{
    /// <summary>The six pieces of standard chess.</summary>
    public static class StandardPieces
    {
        // Static fields are initialised in textual order: offsets must come before the pieces.
        private static readonly Offset[] Straight =
        {
            new Offset(1, 0), new Offset(-1, 0), new Offset(0, 1), new Offset(0, -1)
        };

        private static readonly Offset[] Diagonal =
        {
            new Offset(1, 1), new Offset(1, -1), new Offset(-1, 1), new Offset(-1, -1)
        };

        private static readonly Offset[] AllDirections =
        {
            new Offset(1, 0), new Offset(-1, 0), new Offset(0, 1), new Offset(0, -1),
            new Offset(1, 1), new Offset(1, -1), new Offset(-1, 1), new Offset(-1, -1)
        };

        private static readonly Offset[] KnightJumps =
        {
            new Offset(1, 2), new Offset(2, 1), new Offset(2, -1), new Offset(1, -2),
            new Offset(-1, -2), new Offset(-2, -1), new Offset(-2, 1), new Offset(-1, 2)
        };

        public static readonly PieceType Pawn =
            new PieceType("pawn", 'P', new IMovementRule[] { new PawnRule() }, isPawn: true);

        public static readonly PieceType Knight =
            new PieceType("knight", 'N', new IMovementRule[] { new LeaperRule(KnightJumps) });

        public static readonly PieceType Bishop =
            new PieceType("bishop", 'B', new IMovementRule[] { new SliderRule(Diagonal) });

        public static readonly PieceType Rook =
            new PieceType("rook", 'R', new IMovementRule[] { new SliderRule(Straight) });

        public static readonly PieceType Queen =
            new PieceType("queen", 'Q', new IMovementRule[] { new SliderRule(AllDirections) });

        public static readonly PieceType King =
            new PieceType(
                "king",
                'K',
                new IMovementRule[] { new LeaperRule(AllDirections), new CastlingRule() },
                isRoyal: true);

        public static readonly IReadOnlyList<PieceType> All =
            new[] { Pawn, Knight, Bishop, Rook, Queen, King };
    }
}
