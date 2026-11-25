using System;
using System.Collections.Generic;

namespace Chess.Core.Movement
{
    /// <summary>Forward push, double push, diagonal captures, en passant and promotion.</summary>
    public sealed class PawnRule : IMovementRule
    {
        public void AddMoves(Position position, Square from, Piece piece, ICollection<MoveCandidate> moves)
        {
            Board board = position.Board;
            int forward = Forward(piece.Color);
            int startRank = piece.Color == PlayerColor.White ? 1 : board.Height - 2;

            Square oneStep = from.Offset(0, forward);
            if (board.Contains(oneStep) && board.IsEmpty(oneStep))
            {
                Add(position, piece.Color, from, oneStep, null, moves);

                Square twoSteps = from.Offset(0, 2 * forward);
                if (from.Rank == startRank && board.Contains(twoSteps) && board.IsEmpty(twoSteps))
                {
                    moves.Add(new MoveCandidate(new Move(from, twoSteps), enPassantTarget: oneStep));
                }
            }

            for (int side = -1; side <= 1; side += 2)
            {
                Square to = from.Offset(side, forward);
                if (!board.Contains(to)) continue;

                Piece target = board[to];
                if (target != null)
                {
                    if (target.Color != piece.Color)
                        Add(position, piece.Color, from, to, to, moves);
                }
                else if (position.EnPassantTarget == to)
                {
                    // The pawn being captured stands beside the moving pawn.
                    moves.Add(new MoveCandidate(new Move(from, to), new Square(to.File, from.Rank)));
                }
            }
        }

        public bool Attacks(Board board, Square from, Square target, PlayerColor color)
        {
            return target.Rank == from.Rank + Forward(color) && Math.Abs(target.File - from.File) == 1;
        }

        private static int Forward(PlayerColor color) => color == PlayerColor.White ? 1 : -1;

        private static void Add(
            Position position,
            PlayerColor color,
            Square from,
            Square to,
            Square? captured,
            ICollection<MoveCandidate> moves)
        {
            int lastRank = color == PlayerColor.White ? position.Board.Height - 1 : 0;
            if (to.Rank != lastRank)
            {
                moves.Add(new MoveCandidate(new Move(from, to), captured));
                return;
            }

            foreach (PieceType promotion in position.Variant.PromotionTypes)
            {
                moves.Add(new MoveCandidate(new Move(from, to, promotion), captured));
            }
        }
    }
}
