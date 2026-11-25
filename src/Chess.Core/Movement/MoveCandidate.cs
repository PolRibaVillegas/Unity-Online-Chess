namespace Chess.Core.Movement
{
    /// <summary>
    /// A move together with all its effects on the board. Because the effects are data,
    /// applying a move needs no special cases for castling or en passant.
    /// </summary>
    public readonly struct MoveCandidate
    {
        public MoveCandidate(
            Move move,
            Square? capturedSquare = null,
            Square? companionFrom = null,
            Square? companionTo = null,
            Square? enPassantTarget = null)
        {
            Move = move;
            CapturedSquare = capturedSquare;
            CompanionFrom = companionFrom;
            CompanionTo = companionTo;
            EnPassantTarget = enPassantTarget;
        }

        public Move Move { get; }

        /// <summary>Square of the captured piece. In en passant it differs from the destination.</summary>
        public Square? CapturedSquare { get; }

        /// <summary>A second piece that moves too (the rook when castling).</summary>
        public Square? CompanionFrom { get; }

        public Square? CompanionTo { get; }

        /// <summary>The en passant target this move creates for the opponent.</summary>
        public Square? EnPassantTarget { get; }

        public bool IsCapture => CapturedSquare.HasValue;

        public bool IsCastling => CompanionFrom.HasValue;

        /// <summary>A plain move or capture on the destination square.</summary>
        public static MoveCandidate Simple(Board board, Square from, Square to)
        {
            return new MoveCandidate(new Move(from, to), board.IsEmpty(to) ? (Square?)null : to);
        }
    }
}
