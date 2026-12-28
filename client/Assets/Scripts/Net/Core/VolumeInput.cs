// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

namespace ChessClient.Net
{
    /// <summary>
    /// Moves the rook of a volume like a piece in a game (see <see cref="MoveInput"/>): by clicking it
    /// and then a cell, or by dragging it there. It can go to every other cell of
    /// <see cref="VolumeSteps"/>.
    /// </summary>
    public sealed class VolumeInput
    {
        // The rook is under the pressed button, so a drag would lift it.
        private bool _held;

        // It was already selected, so a click on it releases it.
        private bool _wasSelected;

        public VolumeInput(int cell)
        {
            Cell = VolumeSteps.Clamp(cell);
        }

        /// <summary>Where the rook is.</summary>
        public int Cell { get; private set; }

        /// <summary>Whether the cells it can go to are shown.</summary>
        public bool IsSelected { get; private set; }

        public bool IsDragged { get; private set; }

        /// <summary>The button went down on a cell. True if that moves the rook there.</summary>
        public bool Press(int cell)
        {
            StopDrag();
            if (cell != Cell) return IsSelected && MoveTo(cell);

            _wasSelected = IsSelected;
            IsSelected = true;
            _held = true;
            return false;
        }

        /// <summary>The mouse moved away with the button down. False if it does not hold the rook.</summary>
        public bool StartDrag()
        {
            IsDragged = _held;
            return IsDragged;
        }

        /// <summary>
        /// The button went up on a cell. True if that moves the rook there. Dropped where it was, it
        /// stays selected.
        /// </summary>
        public bool Release(int cell)
        {
            bool held = _held;
            bool dragged = IsDragged;
            StopDrag();

            if (dragged) return cell != Cell && MoveTo(cell);

            if (held && _wasSelected) IsSelected = false;
            return false;
        }

        /// <summary>Releases the rook where it was.</summary>
        public void Clear()
        {
            IsSelected = false;
            StopDrag();
        }

        private bool MoveTo(int cell)
        {
            Cell = VolumeSteps.Clamp(cell);
            Clear();
            return true;
        }

        private void StopDrag()
        {
            _held = false;
            IsDragged = false;
        }
    }
}
