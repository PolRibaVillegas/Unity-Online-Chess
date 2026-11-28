using System;
using Chess.Core;
using ChessClient.App;
using ChessClient.Game;
using ChessClient.UI;
using ChessClient.Views;
using UnityEngine;

namespace ChessClient.Screens
{
    /// <summary>
    /// Sets up the Game scene: creates the game, the board and the controller, and keeps the camera framed.
    /// </summary>
    public sealed class GameScreen : MonoBehaviour
    {
        // Space around the board, in squares, for the coordinates.
        private const float Margin = 0.8f;

        [Tooltip("Debug only: start from this position. Leave empty for a normal game.")]
        [SerializeField] private string startFen = "";

        private GameState _game;
        private BoardView _boardView;
        private GameController _controller;
        private Camera _camera;

        private void Start()
        {
            _camera = Camera.main;
            _game = CreateGame();

            _boardView = new GameObject(nameof(BoardView)).AddComponent<BoardView>();
            _boardView.Build(_game.Board.Width, _game.Board.Height);

            RectTransform canvas = UiFactory.CreateCanvas("Canvas");
            var topLeft = new Vector2(0f, 1f);
            UiFactory.CreateButton(canvas, "Flip board", topLeft, new Vector2(30f, -30f), _boardView.Flip);
            UiFactory.CreateButton(canvas, "Back to menu", topLeft, new Vector2(30f, -120f), AppFlow.Instance.GoToMain);

            // Created last, so the picker covers the other buttons while it is open.
            var picker = new PromotionPicker(canvas);
            _controller = new GameController(_game, _boardView, picker);
        }

        private void LateUpdate()
        {
            if (_game == null || _camera == null) return;

            float halfWidth = _game.Board.Width / 2f + Margin;
            float halfHeight = _game.Board.Height / 2f + Margin;
            _camera.orthographicSize = Mathf.Max(halfHeight, halfWidth / _camera.aspect);
        }

        private GameState CreateGame()
        {
            if (string.IsNullOrWhiteSpace(startFen)) return GameState.NewGame();

            try
            {
                return GameState.FromFen(startFen.Trim());
            }
            catch (FormatException exception)
            {
                Debug.LogError("Invalid start FEN, starting a normal game. " + exception.Message);
                return GameState.NewGame();
            }
        }
    }
}
