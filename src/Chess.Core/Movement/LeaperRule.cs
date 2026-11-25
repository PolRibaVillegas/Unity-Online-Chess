using System;
using System.Collections.Generic;

namespace Chess.Core.Movement
{
    /// <summary>Jumps to fixed offsets, ignoring pieces in between (knight, king).</summary>
    public sealed class LeaperRule : IMovementRule
    {
        private readonly Offset[] _offsets;

        public LeaperRule(params Offset[] offsets)
        {
            _offsets = offsets ?? throw new ArgumentNullException(nameof(offsets));
        }

        public void AddMoves(Position position, Square from, Piece piece, ICollection<MoveCandidate> moves)
        {
            Board board = position.Board;
            foreach (Offset offset in _offsets)
            {
                Square to = from.Offset(offset.Files, offset.Ranks);
                if (!board.Contains(to)) continue;

                Piece target = board[to];
                if (target != null && target.Color == piece.Color) continue;

                moves.Add(MoveCandidate.Simple(board, from, to));
            }
        }

        public bool Attacks(Board board, Square from, Square target, PlayerColor color)
        {
            foreach (Offset offset in _offsets)
            {
                if (from.File + offset.Files == target.File && from.Rank + offset.Ranks == target.Rank)
                    return true;
            }

            return false;
        }
    }
}
