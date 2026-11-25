using System;
using System.Collections.Generic;

namespace Chess.Core.Movement
{
    /// <summary>Castling, driven by the variant's castling definitions.</summary>
    public sealed class CastlingRule : IMovementRule
    {
        public void AddMoves(Position position, Square from, Piece piece, ICollection<MoveCandidate> moves)
        {
            IReadOnlyList<CastlingDefinition> castlings = position.Variant.Castlings;
            for (int i = 0; i < castlings.Count; i++)
            {
                CastlingDefinition castling = castlings[i];
                if (castling.Color != piece.Color || castling.KingFrom != from) continue;
                if (!position.HasCastlingRight(i)) continue;

                Piece rook = position.Board[castling.RookFrom];
                if (rook == null || rook.Color != piece.Color || rook.Type != castling.RookType) continue;
                if (!IsPathClear(position.Board, castling)) continue;
                if (IsKingPathAttacked(position, castling, piece.Color.Opponent())) continue;

                moves.Add(new MoveCandidate(
                    new Move(castling.KingFrom, castling.KingTo),
                    companionFrom: castling.RookFrom,
                    companionTo: castling.RookTo));
            }
        }

        // Castling never captures, so it adds no attacks.
        public bool Attacks(Board board, Square from, Square target, PlayerColor color) => false;

        private static bool IsPathClear(Board board, CastlingDefinition castling)
        {
            int rank = castling.KingFrom.Rank;
            int first = Math.Min(
                Math.Min(castling.KingFrom.File, castling.KingTo.File),
                Math.Min(castling.RookFrom.File, castling.RookTo.File));
            int last = Math.Max(
                Math.Max(castling.KingFrom.File, castling.KingTo.File),
                Math.Max(castling.RookFrom.File, castling.RookTo.File));

            for (int file = first; file <= last; file++)
            {
                Square square = new Square(file, rank);
                if (square == castling.KingFrom || square == castling.RookFrom) continue;
                if (!board.IsEmpty(square)) return false;
            }

            return true;
        }

        // The king may not castle out of, through, or into check.
        private static bool IsKingPathAttacked(Position position, CastlingDefinition castling, PlayerColor attacker)
        {
            int step = Math.Sign(castling.KingTo.File - castling.KingFrom.File);
            Square square = castling.KingFrom;
            while (true)
            {
                if (position.IsSquareAttacked(square, attacker)) return true;
                if (square == castling.KingTo) return false;
                square = square.Offset(step, 0);
            }
        }
    }
}
