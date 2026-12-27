// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System.Linq;
using Chess.Core;

namespace ChessClient.Net
{
    /// <summary>
    /// Turns pressing, dragging and releasing on the squares of a board into a selected piece and a
    /// chosen move. A move is chosen by clicking the piece and then its destination, or by dragging
    /// the piece there. Every question about the rules is answered by the GameState it is given.
    /// </summary>
    public sealed class MoveInput
    {
        // The piece under the pressed button, which a drag would lift.
        private Square? _held;

        // The held piece was already selected, so a click on it releases it.
        private bool _wasSelected;

        /// <summary>The piece whose destinations are shown, or null.</summary>
        public Square? Selected { get; private set; }

        /// <summary>Where the piece being dragged comes from, or null.</summary>
        public Square? Dragged { get; private set; }

        /// <summary>
        /// The button went down on a square. True if that chooses the move from the piece that was
        /// selected to this square. Otherwise the piece on it is selected, if it can move.
        /// </summary>
        public bool Press(GameState game, Square square)
        {
            _held = null;
            Dragged = null;
            if (Selected.HasValue && IsTarget(game, Selected.Value, square)) return true;

            _wasSelected = Selected == square;
            Selected = game.LegalMovesFrom(square).Count > 0 ? square : (Square?)null;
            _held = Selected;
            return false;
        }

        /// <summary>The mouse moved away with the button down. False if there is no piece to drag.</summary>
        public bool StartDrag()
        {
            Dragged = _held;
            return Dragged.HasValue;
        }

        /// <summary>
        /// The button went up, on a square or outside the board (null). True if that chooses the move
        /// from the selected piece to this square. After any other drop the piece stays selected.
        /// </summary>
        public bool Release(GameState game, Square? square)
        {
            Square? held = _held;
            Square? dragged = Dragged;
            StopDrag();

            if (dragged.HasValue) return square.HasValue && IsTarget(game, dragged.Value, square.Value);

            if (held.HasValue && _wasSelected) Selected = null;
            return false;
        }

        /// <summary>Forgets the selected piece, and the drag if there is one.</summary>
        public void Clear()
        {
            Selected = null;
            StopDrag();
        }

        /// <summary>The position may have changed: forgets a piece that can no longer move.</summary>
        public void Update(GameState game)
        {
            if (Selected.HasValue && game.LegalMovesFrom(Selected.Value).Count == 0) Clear();
        }

        private void StopDrag()
        {
            _held = null;
            Dragged = null;
        }

        private static bool IsTarget(GameState game, Square from, Square to) =>
            game.LegalMovesFrom(from).Any(move => move.To == to);
    }
}
