using System;
using System.Collections.Generic;

namespace Chess.Core.Movement
{
    /// <summary>Slides along directions until blocked (rook, bishop, queen).</summary>
    public sealed class SliderRule : IMovementRule
    {
        private readonly Offset[] _directions;

        public SliderRule(params Offset[] directions)
        {
            _directions = directions ?? throw new ArgumentNullException(nameof(directions));
        }

        public void AddMoves(Position position, Square from, Piece piece, ICollection<MoveCandidate> moves)
        {
            Board board = position.Board;
            foreach (Offset direction in _directions)
            {
                Square to = from.Offset(direction.Files, direction.Ranks);
                while (board.Contains(to))
                {
                    Piece target = board[to];
                    if (target == null || target.Color != piece.Color)
                        moves.Add(MoveCandidate.Simple(board, from, to));

                    if (target != null) break;
                    to = to.Offset(direction.Files, direction.Ranks);
                }
            }
        }

        public bool Attacks(Board board, Square from, Square target, PlayerColor color)
        {
            foreach (Offset direction in _directions)
            {
                Square current = from.Offset(direction.Files, direction.Ranks);
                while (board.Contains(current))
                {
                    if (current == target) return true;
                    if (!board.IsEmpty(current)) break;
                    current = current.Offset(direction.Files, direction.Ranks);
                }
            }

            return false;
        }
    }
}
