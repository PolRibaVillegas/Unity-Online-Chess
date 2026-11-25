namespace Chess.Core.Rules
{
    /// <summary>
    /// Material-only test for standard chess. It does not detect blocked positions
    /// (for example, locked pawn chains) in which mate is also impossible.
    /// Any piece type other than king, knight and bishop counts as enough to mate.
    /// </summary>
    public sealed class StandardMaterialRule : IMaterialRule
    {
        public bool CanPossiblyCheckmate(Board board, PlayerColor color)
        {
            int ownKnights = 0;
            int ownBishops = 0;
            bool anyPawn = false;
            bool anyKnight = false;
            bool opponentHasBlocker = false; // an opponent piece other than king or queen
            bool lightBishop = false;
            bool darkBishop = false;

            foreach (Square square in board.Squares())
            {
                Piece piece = board[square];
                if (piece == null) continue;

                PieceType type = piece.Type;
                bool own = piece.Color == color;

                if (own && type != StandardPieces.King && type != StandardPieces.Knight && type != StandardPieces.Bishop)
                    return true;

                if (!own && type != StandardPieces.King && type != StandardPieces.Queen)
                    opponentHasBlocker = true;

                if (type == StandardPieces.Pawn) anyPawn = true;

                if (type == StandardPieces.Knight)
                {
                    anyKnight = true;
                    if (own) ownKnights++;
                }

                if (type == StandardPieces.Bishop)
                {
                    if (own) ownBishops++;
                    if ((square.File + square.Rank) % 2 == 0) darkBishop = true;
                    else lightBishop = true;
                }
            }

            if (ownKnights > 0)
            {
                // A lone knight needs an opponent piece that can block its own king.
                return ownKnights > 1 || ownBishops > 0 || opponentHasBlocker;
            }

            if (ownBishops > 0)
            {
                // Bishops confined to one square color need help from pawns or knights.
                return (lightBishop && darkBishop) || anyPawn || anyKnight;
            }

            return false;
        }
    }
}
