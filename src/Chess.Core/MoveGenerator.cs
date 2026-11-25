using System.Collections.Generic;
using Chess.Core.Movement;

namespace Chess.Core
{
    internal static class MoveGenerator
    {
        /// <summary>
        /// Pseudo-legal moves filtered so the mover's royal piece is never left attacked.
        /// The position is modified while testing and restored before returning.
        /// </summary>
        public static List<MoveCandidate> LegalMoves(Position position)
        {
            PlayerColor mover = position.SideToMove;
            var pseudoLegal = new List<MoveCandidate>(64);

            for (int rank = 0; rank < position.Board.Height; rank++)
            {
                for (int file = 0; file < position.Board.Width; file++)
                {
                    var from = new Square(file, rank);
                    Piece piece = position.Board[from];
                    if (piece == null || piece.Color != mover) continue;

                    IReadOnlyList<IMovementRule> rules = piece.Type.MovementRules;
                    for (int i = 0; i < rules.Count; i++)
                    {
                        rules[i].AddMoves(position, from, piece, pseudoLegal);
                    }
                }
            }

            var legal = new List<MoveCandidate>(pseudoLegal.Count);
            foreach (MoveCandidate candidate in pseudoLegal)
            {
                Position.UndoInfo undo = position.Make(candidate);
                if (!position.FindCheckedRoyal(mover).HasValue) legal.Add(candidate);
                position.Unmake(candidate, undo);
            }

            return legal;
        }
    }
}
