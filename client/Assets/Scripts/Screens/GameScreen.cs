using System;
using Chess.Core;
using ChessClient.App;
using ChessClient.Game;
using ChessClient.Net;
using ChessClient.UI;
using ChessClient.Views;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>
    /// Sets up the Game scene. Opened from the menu, it is a local game: board, controller, HUD and
    /// a local clock. Opened for an online match, it shows the board from the player's side and the
    /// two players, without moves or clocks, until the server plays the game (Phase 6).
    /// It also keeps the camera framed.
    /// </summary>
    public sealed class GameScreen : MonoBehaviour
    {
        // Space around the board, in squares, for the coordinates.
        private const float Margin = 0.8f;
        private const double SecondsPerPlayer = 5 * 60;

        [Tooltip("Debug only: start from this position. Leave empty for a normal game.")]
        [SerializeField] private string startFen = "";

        private GameState _game;
        private BoardView _boardView;
        private GameController _controller;
        private Camera _camera;
        private RectTransform _canvas;
        private GameHud _hud;
        private LocalClock _clock;
        private int _firstMoveNumber;

        // Only in an online match.
        private MatchmakingClient _matchmaking;
        private Button _leaveButton;

        private void Start()
        {
            _camera = Camera.main;

            AppFlow app = AppFlow.Instance;
            MatchInfo match = null;
            if (app.OnlineGameRequested)
            {
                // The match may have ended between being found and this scene starting.
                if (app.Matchmaking.State != MatchmakingState.InMatch)
                {
                    app.GoToMain();
                    return;
                }

                match = app.Matchmaking.CurrentMatch;
            }

            _game = match == null ? CreateGame() : GameState.NewGame();
            _firstMoveNumber = _game.FullmoveNumber;

            _boardView = new GameObject(nameof(BoardView)).AddComponent<BoardView>();
            _boardView.Build(_game.Board.Width, _game.Board.Height);

            _canvas = UiFactory.CreateCanvas("Canvas");
            if (match == null) StartLocalGame();
            else StartOnlineMatch(app, match);
        }

        private void StartLocalGame()
        {
            var topLeft = new Vector2(0f, 1f);
            UiFactory.CreateButton(_canvas, "Flip board", topLeft, new Vector2(30f, -30f), _boardView.Flip);
            UiFactory.CreateButton(_canvas, "Back to menu", topLeft, new Vector2(30f, -120f), AppFlow.Instance.GoToMain);

            _hud = new GameHud(_canvas);
            _clock = new LocalClock(SecondsPerPlayer);

            // The picker is added to the canvas when it opens, so it covers the buttons and HUD.
            var picker = new PromotionPicker(_canvas);
            _controller = new GameController(_game, _boardView, picker);
            _controller.MoveApplied += OnPositionChanged;
            OnPositionChanged();
        }

        // No controller, so the board takes no moves, and no local clock, so nothing counts down.
        private void StartOnlineMatch(AppFlow app, MatchInfo match)
        {
            PlayerColor mine = match.IsWhite ? PlayerColor.White : PlayerColor.Black;
            _boardView.SetOrientation(mine);
            _boardView.Show(_game.Board);

            var topLeft = new Vector2(0f, 1f);
            _leaveButton = UiFactory.CreateButton(
                _canvas, MatchmakingTexts.LeaveMatch, topLeft, new Vector2(30f, -30f), OnLeaveMatch);

            PlayerSession me = app.Session;
            string myName = me == null ? "You" : me.Username + " (Elo " + me.Elo + ")";
            UiFactory.CreateLabel(
                _canvas, myName + "  vs  " + match.OpponentName + " (Elo " + match.OpponentElo + ")", 36f,
                new Vector2(0.5f, 1f), new Vector2(0f, -30f), new Vector2(1000f, 80f));

            _hud = new GameHud(_canvas);
            _hud.ShowText("You play " + mine + "\n\nMoves arrive\nin Phase 6.");
            _hud.ShowClocks(match.InitialSeconds, match.InitialSeconds, null, mine);

            // The match ends when the server says so. AppFlow then returns to the menu.
            _matchmaking = app.Matchmaking;
            _matchmaking.Changed += RefreshLeaveButton;
            RefreshLeaveButton();
        }

        private void OnDestroy()
        {
            if (_matchmaking != null) _matchmaking.Changed -= RefreshLeaveButton;
        }

        private void OnLeaveMatch()
        {
            if (_matchmaking.CanLeaveMatch) _matchmaking.LeaveMatch();
        }

        private void RefreshLeaveButton()
        {
            // The button can already be gone while the game is closing.
            if (_leaveButton != null) _leaveButton.interactable = _matchmaking.CanLeaveMatch;
        }

        private void Update()
        {
            if (_clock == null) return;

            UpdateClock();
            _hud.ShowClocks(
                _clock.Remaining(PlayerColor.White), _clock.Remaining(PlayerColor.Black),
                _clock.Running, _boardView.Orientation);
        }

        private void OnPositionChanged()
        {
            // Updated right away, so the time up to this move is charged to the player who made it.
            UpdateClock();
            _hud.ShowStatus(_game);
            _hud.ShowMoves(_game.History, _firstMoveNumber);
        }

        // Real time, so the clock stays correct if the window loses focus and Unity pauses.
        private void UpdateClock()
        {
            _clock.Update(Time.realtimeSinceStartupAsDouble, _game.IsOver ? (PlayerColor?)null : _game.SideToMove);
        }

        private void LateUpdate()
        {
            if (_game == null || _camera == null) return;

            float halfWidth = _game.Board.Width / 2f + Margin;
            float halfHeight = _game.Board.Height / 2f + Margin;

            // The share of the screen width left for the board between the two side columns.
            float free = Mathf.Max(0.2f, 1f - 2f * GameHud.SideWidth / _canvas.rect.width);
            _camera.orthographicSize = Mathf.Max(halfHeight, halfWidth / (_camera.aspect * free));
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
