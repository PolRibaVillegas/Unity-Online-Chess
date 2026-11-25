using System.Collections.Generic;

namespace Chess.Core.Movement
{
    /// <summary>
    /// One way a piece can move. A piece type combines one or more rules.
    /// Rules are stateless and only read the position.
    /// </summary>
    public interface IMovementRule
    {
        /// <summary>
        /// Adds the pseudo-legal moves of the piece on <paramref name="from"/>.
        /// Rules do not need to check whether the mover's royal piece ends up attacked.
        /// </summary>
        void AddMoves(Position position, Square from, Piece piece, ICollection<MoveCandidate> moves);

        /// <summary>True if a piece of this color on <paramref name="from"/> attacks <paramref name="target"/>.</summary>
        bool Attacks(Board board, Square from, Square target, PlayerColor color);
    }
}
