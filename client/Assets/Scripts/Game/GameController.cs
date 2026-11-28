using System.Linq;
using Chess.Core;
using ChessClient.Views;
using UnityEngine;

namespace ChessClient.Game
{
    /// <summary>
    /// Sits between the input and the game: turns clicks into moves and tells the board what to show.
    /// Every question about the rules is answered by GameState.
    /// </summary>
    public sealed class GameController
    {
        private readonly GameState _game;
        private readonly BoardView _boardView;
        private readonly PromotionPicker _picker;

        private Square? _selected;

        public GameController(GameState game, BoardView boardView, PromotionPicker picker)
        {
            _game = game;
            _boardView = boardView;
            _picker = picker;

            _boardView.SquareClicked += OnSquareClicked;
            ShowPosition();
        }

        private void OnSquareClicked(Square square)
        {
            if (_picker.IsOpen) return;

            if (_selected.HasValue && IsTarget(_selected.Value, square))
            {
                RequestMove(_selected.Value, square);
                return;
            }

            // Only pieces that can move are selectable. Clicking the selected piece again releases it.
            bool canSelect = _selected != square && _game.LegalMovesFrom(square).Count > 0;
            Select(canSelect ? square : (Square?)null);
        }

        private bool IsTarget(Square from, Square to) => _game.LegalMovesFrom(from).Any(move => move.To == to);

        private void RequestMove(Square from, Square to)
        {
            if (!_game.IsPromotion(from, to))
            {
                Apply(new Move(from, to));
                return;
            }

            _picker.Open(
                _game.Variant.PromotionTypes,
                choice => Apply(new Move(from, to, choice)),
                () => Select(null));
        }

        private void Apply(Move move)
        {
            if (!_game.TryApply(move)) return;

            _selected = null;
            ShowPosition();

            // Temporary: the status text of the next step replaces this.
            if (_game.IsOver) Debug.Log("Game over: " + _game.Status + ", winner: " + (_game.Winner?.ToString() ?? "none"));
        }

        private void Select(Square? square)
        {
            _selected = square;
            _boardView.ShowSelection(square);
            _boardView.ShowTargets(square.HasValue
                ? _game.LegalMovesFrom(square.Value).Select(move => move.To)
                : null);
        }

        private void ShowPosition()
        {
            _boardView.Show(_game.Board);

            MoveRecord last = _game.History.Count > 0 ? _game.History[_game.History.Count - 1] : null;
            _boardView.ShowLastMove(last?.Move.From, last?.Move.To);
            _boardView.ShowCheck(_game.CheckedSquare);
            Select(_selected);
        }
    }
}
