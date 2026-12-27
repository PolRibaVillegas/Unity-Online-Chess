using System;
using System.Linq;
using Chess.Core;
using ChessClient.Views;

namespace ChessClient.Game
{
    /// <summary>
    /// Sits between the input and the game: turns clicks into moves and tells the board what to show.
    /// Every question about the rules is answered by GameState. Where the position comes from and
    /// what happens to a chosen move depend on the kind of game, local or online.
    /// </summary>
    public sealed class GameController
    {
        private readonly Func<GameState> _position;
        private readonly Func<bool> _acceptsMoves;
        private readonly Func<Move, bool> _submit;
        private readonly BoardView _boardView;
        private readonly PromotionPicker _picker;

        private Square? _selected;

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

            _boardView.SquareClicked += OnSquareClicked;
            Refresh();
        }

        /// <summary>Shows the current position. Call it when the position changed from outside.</summary>
        public void Refresh()
        {
            GameState game = _position();
            bool accepts = game != null && _acceptsMoves();
            if (!accepts) _picker.Close();
            if (game == null) return;

            if (_selected.HasValue && (!accepts || game.LegalMovesFrom(_selected.Value).Count == 0))
                _selected = null;

            _boardView.Show(game.Board);

            MoveRecord last = game.History.Count > 0 ? game.History[game.History.Count - 1] : null;
            _boardView.ShowLastMove(last?.Move.From, last?.Move.To);
            _boardView.ShowCheck(game.CheckedSquare);
            Select(_selected);
        }

        private void OnSquareClicked(Square square)
        {
            GameState game = _position();
            if (_picker.IsOpen || game == null || !_acceptsMoves()) return;

            if (_selected.HasValue && IsTarget(_selected.Value, square))
            {
                RequestMove(_selected.Value, square);
                return;
            }

            // Only pieces that can move are selectable. Clicking the selected piece again releases it.
            bool canSelect = _selected != square && game.LegalMovesFrom(square).Count > 0;
            Select(canSelect ? square : (Square?)null);
        }

        private bool IsTarget(Square from, Square to) => _position().LegalMovesFrom(from).Any(move => move.To == to);

        private void RequestMove(Square from, Square to)
        {
            GameState game = _position();
            if (!game.IsPromotion(from, to))
            {
                Apply(new Move(from, to));
                return;
            }

            _picker.Open(
                game.Variant.PromotionTypes,
                game.SideToMove,
                choice => Apply(new Move(from, to, choice)),
                () => Select(null));
        }

        private void Apply(Move move)
        {
            _selected = null;
            bool taken = _submit(move);

            Refresh();
            if (taken) MoveApplied?.Invoke();
        }

        private void Select(Square? square)
        {
            _selected = square;
            _boardView.ShowSelection(square);
            _boardView.ShowTargets(square.HasValue
                ? _position().LegalMovesFrom(square.Value).Select(move => move.To)
                : null);
        }
    }
}
