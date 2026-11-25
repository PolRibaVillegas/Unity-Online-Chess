using System.Collections.Generic;
using Chess.Core.Movement;

namespace Chess.Core
{
    /// <summary>
    /// A snapshot of everything that affects which moves are legal, plus the move counters.
    /// Read-only outside Chess.Core.
    /// </summary>
    public sealed class Position
    {
        internal Position(
            Variant variant,
            Board board,
            PlayerColor sideToMove,
            int castlingRights,
            Square? enPassantTarget,
            int halfmoveClock,
            int fullmoveNumber)
        {
            Variant = variant;
            Board = board;
            SideToMove = sideToMove;
            CastlingRights = castlingRights;
            EnPassantTarget = enPassantTarget;
            HalfmoveClock = halfmoveClock;
            FullmoveNumber = fullmoveNumber;
        }

        public Variant Variant { get; }

        public Board Board { get; }

        public PlayerColor SideToMove { get; private set; }

        /// <summary>Bit i is set while Variant.Castlings[i] is still available.</summary>
        internal int CastlingRights { get; private set; }

        public Square? EnPassantTarget { get; private set; }

        public int HalfmoveClock { get; private set; }

        public int FullmoveNumber { get; private set; }

        public bool HasCastlingRight(int castlingIndex) => (CastlingRights & (1 << castlingIndex)) != 0;

        public bool IsSquareAttacked(Square target, PlayerColor attacker)
        {
            for (int rank = 0; rank < Board.Height; rank++)
            {
                for (int file = 0; file < Board.Width; file++)
                {
                    var from = new Square(file, rank);
                    Piece piece = Board[from];
                    if (piece == null || piece.Color != attacker) continue;

                    IReadOnlyList<IMovementRule> rules = piece.Type.MovementRules;
                    for (int i = 0; i < rules.Count; i++)
                    {
                        if (rules[i].Attacks(Board, from, target, attacker)) return true;
                    }
                }
            }

            return false;
        }

        /// <summary>The first attacked royal piece of this color, or null if none is in check.</summary>
        public Square? FindCheckedRoyal(PlayerColor color)
        {
            for (int rank = 0; rank < Board.Height; rank++)
            {
                for (int file = 0; file < Board.Width; file++)
                {
                    var square = new Square(file, rank);
                    Piece piece = Board[square];
                    if (piece == null || piece.Color != color || !piece.Type.IsRoyal) continue;
                    if (IsSquareAttacked(square, color.Opponent())) return square;
                }
            }

            return null;
        }

        internal Position Clone()
        {
            return new Position(
                Variant, Board.Clone(), SideToMove, CastlingRights, EnPassantTarget, HalfmoveClock, FullmoveNumber);
        }

        internal UndoInfo Make(in MoveCandidate candidate)
        {
            Square from = candidate.Move.From;
            Square to = candidate.Move.To;
            Piece moved = Board[from];
            Piece captured = null;

            var undo = new UndoInfo
            {
                Moved = moved,
                CastlingRights = CastlingRights,
                EnPassantTarget = EnPassantTarget,
                HalfmoveClock = HalfmoveClock,
                FullmoveNumber = FullmoveNumber
            };

            if (candidate.CapturedSquare.HasValue)
            {
                captured = Board[candidate.CapturedSquare.Value];
                Board[candidate.CapturedSquare.Value] = null;
                undo.Captured = captured;
            }

            Board[from] = null;

            Piece companion = null;
            if (candidate.CompanionFrom.HasValue)
            {
                companion = Board[candidate.CompanionFrom.Value];
                Board[candidate.CompanionFrom.Value] = null;
            }

            Board[to] = candidate.Move.Promotion == null
                ? moved
                : new Piece(candidate.Move.Promotion, moved.Color);

            if (candidate.CompanionTo.HasValue) Board[candidate.CompanionTo.Value] = companion;

            UpdateCastlingRights(from, to);
            EnPassantTarget = candidate.EnPassantTarget;
            HalfmoveClock = moved.Type.IsPawn || captured != null ? 0 : HalfmoveClock + 1;
            if (SideToMove == PlayerColor.Black) FullmoveNumber++;
            SideToMove = SideToMove.Opponent();

            return undo;
        }

        internal void Unmake(in MoveCandidate candidate, in UndoInfo undo)
        {
            Piece companion = null;
            if (candidate.CompanionTo.HasValue)
            {
                companion = Board[candidate.CompanionTo.Value];
                Board[candidate.CompanionTo.Value] = null;
            }

            Board[candidate.Move.To] = null;
            Board[candidate.Move.From] = undo.Moved;

            if (candidate.CompanionFrom.HasValue) Board[candidate.CompanionFrom.Value] = companion;
            if (candidate.CapturedSquare.HasValue) Board[candidate.CapturedSquare.Value] = undo.Captured;

            CastlingRights = undo.CastlingRights;
            EnPassantTarget = undo.EnPassantTarget;
            HalfmoveClock = undo.HalfmoveClock;
            FullmoveNumber = undo.FullmoveNumber;
            SideToMove = SideToMove.Opponent();
        }

        // A right is lost when a move starts or ends on the king's or rook's home square.
        // That covers moving either piece and capturing the rook.
        private void UpdateCastlingRights(Square from, Square to)
        {
            if (CastlingRights == 0) return;

            IReadOnlyList<CastlingDefinition> castlings = Variant.Castlings;
            for (int i = 0; i < castlings.Count; i++)
            {
                CastlingDefinition castling = castlings[i];
                if (from == castling.KingFrom || from == castling.RookFrom ||
                    to == castling.KingFrom || to == castling.RookFrom)
                {
                    CastlingRights &= ~(1 << i);
                }
            }
        }

        internal struct UndoInfo
        {
            public Piece Moved;
            public Piece Captured;
            public int CastlingRights;
            public Square? EnPassantTarget;
            public int HalfmoveClock;
            public int FullmoveNumber;
        }
    }
}
