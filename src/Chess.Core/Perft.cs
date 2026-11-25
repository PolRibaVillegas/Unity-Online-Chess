using System;
using System.Collections.Generic;
using Chess.Core.Movement;

namespace Chess.Core
{
    /// <summary>Counts leaf nodes of the legal move tree. Used to verify move generation.</summary>
    public static class Perft
    {
        /// <summary>
        /// Counts the sequences of <paramref name="depth"/> legal moves from the current position.
        /// Draw rules are ignored, as in standard perft. The game is not modified.
        /// </summary>
        public static long Count(GameState game, int depth)
        {
            if (game == null) throw new ArgumentNullException(nameof(game));
            if (depth < 0) throw new ArgumentOutOfRangeException(nameof(depth));

            return Count(game.ClonePosition(), depth);
        }

        private static long Count(Position position, int depth)
        {
            if (depth == 0) return 1;

            List<MoveCandidate> moves = MoveGenerator.LegalMoves(position);
            if (depth == 1) return moves.Count;

            long nodes = 0;
            foreach (MoveCandidate move in moves)
            {
                Position.UndoInfo undo = position.Make(move);
                nodes += Count(position, depth - 1);
                position.Unmake(move, undo);
            }

            return nodes;
        }
    }
}
