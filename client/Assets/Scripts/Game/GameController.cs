using System;
using System.Linq;
using Chess.Core;
using ChessClient.Net;
using ChessClient.Views;

namespace ChessClient.Game
{
    /// <summary>
    /// Sits between the input and the game: turns clicks and drags into moves and tells the
    /// board what to show. Every question about the rules is answered by GameState. Where the position
    /// comes from and what happens to a chosen move depend on the kind of game, local or online.
    /// </summary>
    public sealed class GameController
    {
        private readonly Func<GameState> _position;
        private readonly Func<bool> _acceptsMoves;
        private readonly Func<Move, bool> _submit;
        private readonly BoardView _boardView;
        private readonly PromotionPicker _picker;
        private readonly MoveInput _input = new MoveInput();

        /// <summary>Raised after the player's move has been taken and shown on the board.</summary>
        public event Action MoveApplied;

        /// <param name="position">The position to show, or null if there is none yet. Asked every time.</param>
        /// <param name="acceptsMoves">Whether the player may choose a move now.</param>
        /// <param name="submit">Plays the chosen move. False if it was not taken.</param>
        public GameController(
            Func<GameState> position, Func<bool> acceptsMoves, Func<Move, bool> submit,
            BoardView boardView, PromotionPicker picker)
        {
            _position = position;
            _acceptsMoves = acceptsMoves;
            _submit = submit;
            _boardView = boardView;
            _picker = picker;

            _boardView.SquarePressed += OnSquarePressed;
            _boardView.DragStarted += OnDragStarted;
            _boardView.SquareReleased += OnSquareReleased;
            _boardView.FocusLost += CancelMove;
            Refresh();
        }

        /// <summary>Shows the current position. Call it when the position changed from outside.</summary>
        public void Refresh()
        {
            GameState game = _position();
            bool accepts = game != null && _acceptsMoves();
            if (!accepts)
            {
                _picker.Close();
                _input.Clear();
            }

            if (game == null) return;

            _input.Update(game);
            // Otherwise a piece is still being dragged, or waits for the promotion to be chosen.
            if (!_input.Selected.HasValue) _boardView.PutBack();

            _boardView.Show(game.Board);

            MoveRecord last = game.History.Count > 0 ? game.History[game.History.Count - 1] : null;
            _boardView.ShowLastMove(last?.Move.From, last?.Move.To);
            _boardView.ShowCheck(game.CheckedSquare);
            ShowSelection();
        }

        private void OnSquarePressed(Square square)
        {
            GameState game = _position();
            if (_picker.IsOpen || game == null || !_acceptsMoves()) return;

            Square? from = _input.Selected;
            if (_input.Press(game, square)) RequestMove(from.Value, square);
            else ShowSelection();
        }

        private void OnDragStarted()
        {
            if (_input.StartDrag()) _boardView.Lift(_input.Dragged.Value);
        }

        private void OnSquareReleased(Square? square)
        {
            GameState game = _position();
            // The press was not for a move, or it already chose one.
            if (_picker.IsOpen || game == null || !_acceptsMoves()) return;

            Square? from = _input.Dragged;
            if (_input.Release(game, square))
            {
                RequestMove(from.Value, square.Value);
                return;
            }

            _boardView.PutBack();
            ShowSelection();
        }

        private void RequestMove(Square from, Square to)
        {
            GameState game = _position();
            if (!game.IsPromotion(from, to))
            {
                Apply(new Move(from, to));
                return;
            }

            // Only if the pawn was dragged: a clicked one stays on its square.
            _boardView.WaitOn(to);
            _picker.Open(
                game.Variant.PromotionTypes,
                game.SideToMove,
                choice => Apply(new Move(from, to, choice)),
                CancelMove);
        }

        // Leaves nothing selected, so that no later press can finish the move by accident.
        private void CancelMove()
        {
            _picker.Close();
            _input.Clear();
            _boardView.PutBack();
            ShowSelection();
        }

        private void Apply(Move move)
        {
            _input.Clear();
            _boardView.PutBack();
            bool taken = _submit(move);

            Refresh();
            if (taken) MoveApplied?.Invoke();
        }

        private void ShowSelection()
        {
            Square? square = _input.Selected;
            _boardView.ShowSelection(square);
            _boardView.ShowTargets(square.HasValue
                ? _position().LegalMovesFrom(square.Value).Select(move => move.To)
                : null);
        }
    }
}
