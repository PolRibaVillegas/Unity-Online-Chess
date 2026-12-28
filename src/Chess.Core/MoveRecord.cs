namespace Chess.Core
{
    /// <summary>One entry of the move history.</summary>
    public sealed class MoveRecord
    {
        internal MoveRecord(Move move, Piece piece, Piece captured, Square? capturedSquare, string san, string fenAfter)
        {
            Move = move;
            Piece = piece;
            Captured = captured;
            CapturedSquare = capturedSquare;
            San = san;
            FenAfter = fenAfter;
        }

        /// <summary>The applied move. For promotions, Promotion is always filled in.</summary>
        public Move Move { get; }

        /// <summary>The piece as it was before moving.</summary>
        public Piece Piece { get; }

        /// <summary>Null when nothing was captured.</summary>
        public Piece Captured { get; }

        /// <summary>Null when nothing was captured. In en passant it is not where the piece moved to.</summary>
        public Square? CapturedSquare { get; }

        public string San { get; }

        public string FenAfter { get; }

        public override string ToString() => San;
    }
}
