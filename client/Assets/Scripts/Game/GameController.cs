using System;
using System.Collections.Generic;
using System.Linq;
using Chess.Core;
using ChessClient.App;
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

        // The moves that led to the position on the board. Null before the first one is shown.
        private IReadOnlyList<MoveRecord> _shownMoves;

        // Where the piece of the move that is being played already is: dropped, or waiting to promote.
        private Square? _droppedOn;

        /// <summary>Raised after the player's move has been taken and shown on the board.</summary>
        public event Action MoveApplied;

        /// <summary>
        /// Whether a move that is taken back sounds. For going through a list of moves: in a match,
        /// it is a move that the server refused.
        /// </summary>
        public bool SoundsBackwards { get; set; }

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
            if (!_input.Selected.HasValue) _boardView.PutBack(true);

            // Only a single move slides, played or taken back. After a jump, like when reconnecting or
            // when a replay goes to another line, the pieces are simply placed.
            bool slide = _shownMoves != null && PieceSlide.IsOneMove(_shownMoves, game.History);
            Action sound = slide ? SoundTo(game) : null;
            _boardView.Show(game.Board, slide, _droppedOn);
            // With the piece: when it arrives, or now if the player has already put it there.
            if (_droppedOn.HasValue) sound?.Invoke();
            else if (sound != null) _boardView.WhenSettled(sound);
            // A copy, because the game adds the next moves to its own list.
            _shownMoves = game.History.ToArray();

            MoveRecord last = game.History.Count > 0 ? game.History[game.History.Count - 1] : null;
            _boardView.ShowLastMove(last?.Move.From, last?.Move.To);
            _boardView.ShowCheck(game.CheckedSquare);
            ShowSelection();
        }

        // For a position that is one move away from the one on the board.
        private Action SoundTo(GameState game)
        {
            if (game.History.Count > _shownMoves.Count) return GameSounds.OfLastMove(game);

            MoveRecord takenBack = _shownMoves[_shownMoves.Count - 1];
            return SoundsBackwards ? GameSounds.OfPlainMove(takenBack.Piece.Type) : null;
        }

        private void OnSquarePressed(Square square)
        {
            GameState game = _position();
            if (_picker.IsOpen || game == null || !_acceptsMoves()) return;

            Square? from = _input.Selected;
            if (_input.Press(game, square)) RequestMove(from.Value, square, false);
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
                RequestMove(from.Value, square.Value, true);
                return;
            }

            _boardView.PutBack(true);
            ShowSelection();
        }

        private void RequestMove(Square from, Square to, bool dropped)
        {
            GameState game = _position();
            if (!game.IsPromotion(from, to))
            {
                Apply(new Move(from, to), dropped);
                return;
            }

            _boardView.WaitOn(from, to);
            _picker.Open(
                game.Variant.PromotionTypes,
                game.SideToMove,
                // The pawn is there already, so the new piece appears in its place.
                choice => Apply(new Move(from, to, choice), true),
                CancelMove);
        }

        /// <summary>
        /// Cancels a move that is being chosen, also by dragging or at the promotion. It leaves nothing
        /// selected, so that no later press can finish the move by accident.
        /// </summary>
        public void CancelMove()
        {
            _picker.Close();
            _input.Clear();
            _boardView.PutBack(true);
            ShowSelection();
        }

        private void Apply(Move move, bool dropped)
        {
            _input.Clear();
            _boardView.PutBack(false);
            _droppedOn = dropped ? move.To : (Square?)null;
            bool taken = _submit(move);

            Refresh();
            _droppedOn = null;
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
