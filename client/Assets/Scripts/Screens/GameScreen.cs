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
    /// a local clock. Opened for an online match, it shows what OnlineGame holds, as the server
    /// decides it, and the dialogs for resigning and for the end of the game.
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
        private OnlineGame _online;
        private PromotionPicker _picker;
        private Button _resignButton;
        private Button _menuButton;
        private RectTransform _resignDialog;
        private RectTransform _endPanel;
        private bool _endShown;

        private void Start()
        {
            _camera = Camera.main;

            AppFlow app = AppFlow.Instance;
            MatchInfo match = null;
            if (app.OnlineGameRequested)
            {
                // The match may have been dropped between being found and this scene starting.
                // A game that already has its result is still shown.
                if (app.Online.Phase == OnlineGamePhase.None)
                {
                    app.GoToMain();
                    return;
                }

                match = app.Online.Match;
            }

            // Online, this only gives the board its size; the position comes from the server.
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
            _controller = new GameController(
                () => _game, () => true, move => _game.TryApply(move), _boardView, picker);
            _controller.MoveApplied += OnPositionChanged;
            OnPositionChanged();
        }

        private void StartOnlineMatch(AppFlow app, MatchInfo match)
        {
            _online = app.Online;
            _boardView.SetOrientation(_online.MyColor);

            var topLeft = new Vector2(0f, 1f);
            var corner = new Vector2(30f, -30f);
            _resignButton = UiFactory.CreateButton(
                _canvas, OnlineGameTexts.Resign, topLeft, corner, OpenResignDialog);
            _menuButton = UiFactory.CreateButton(
                _canvas, OnlineGameTexts.BackToMenu, topLeft, corner, BackToMenu);

            PlayerSession me = app.Session;
            string myName = me == null ? "You" : me.Username + " (Elo " + me.Elo + ")";
            UiFactory.CreateLabel(
                _canvas, myName + "  vs  " + match.OpponentName + " (Elo " + match.OpponentElo + ")", 36f,
                new Vector2(0.5f, 1f), new Vector2(0f, -30f), new Vector2(1000f, 80f));

            _hud = new GameHud(_canvas);
            _picker = new PromotionPicker(_canvas);
            _controller = new GameController(
                () => _online.Position, () => _online.CanMove,
                move => _online.TryMove(move.From, move.To, move.Promotion), _boardView, _picker);

            _online.Changed += RefreshOnline;
            RefreshOnline();
        }

        private void OnDestroy()
        {
            if (_online != null) _online.Changed -= RefreshOnline;
        }

        private void RefreshOnline()
        {
            // None: the game was dropped and the screen is about to be left. The other check is
            // for a game that is closing, when the buttons can already be gone.
            if (_online.Phase == OnlineGamePhase.None || _resignButton == null) return;

            bool over = _online.Phase == OnlineGamePhase.Over;

            _controller.Refresh();
            _hud.ShowText(OnlineGameTexts.Status(_online));
            if (_online.Position != null) _hud.ShowMoves(_online.Position.History, _online.FirstMoveNumber);
            ShowOnlineClocks();

            _resignButton.gameObject.SetActive(!over);
            _resignButton.interactable = _online.CanResign;
            _menuButton.gameObject.SetActive(over);
            if (!_online.CanResign) CloseResignDialog();

            // Once: "View board" closes it for good.
            if (over && !_endShown) OpenEndPanel();
        }

        private void ShowOnlineClocks()
        {
            _hud.ShowClocks(
                _online.SecondsLeft(PlayerColor.White), _online.SecondsLeft(PlayerColor.Black),
                _online.RunningClock, _boardView.Orientation);
        }

        private void OpenResignDialog()
        {
            if (!_online.CanResign || _resignDialog != null) return;

            _resignDialog = UiFactory.CreateOverlay(_canvas, "Resign dialog");
            var center = new Vector2(0.5f, 0.5f);
            UiFactory.CreateLabel(
                _resignDialog, OnlineGameTexts.ResignQuestion, 48f, center, new Vector2(0f, 90f),
                new Vector2(700f, 80f));
            UiFactory.CreateButton(_resignDialog, OnlineGameTexts.Resign, center, Vector2.zero, () =>
            {
                CloseResignDialog();
                _online.Resign();
            });
            UiFactory.CreateButton(
                _resignDialog, OnlineGameTexts.KeepPlaying, center, new Vector2(0f, -90f), CloseResignDialog);
        }

        private void CloseResignDialog()
        {
            if (_resignDialog == null) return;

            Destroy(_resignDialog.gameObject);
            _resignDialog = null;
        }

        private void OpenEndPanel()
        {
            _endShown = true;
            _endPanel = UiFactory.CreateOverlay(_canvas, "End of game");
            var center = new Vector2(0.5f, 0.5f);
            UiFactory.CreateLabel(
                _endPanel, OnlineGameTexts.Title(_online), 64f, center, new Vector2(0f, 150f),
                new Vector2(900f, 90f));
            UiFactory.CreateLabel(
                _endPanel, OnlineGameTexts.Reason(_online.Reason), 40f, center, new Vector2(0f, 60f),
                new Vector2(900f, 110f));
            UiFactory.CreateButton(
                _endPanel, OnlineGameTexts.BackToMenu, center, new Vector2(0f, -50f), BackToMenu);
            UiFactory.CreateButton(
                _endPanel, OnlineGameTexts.ViewBoard, center, new Vector2(0f, -140f), CloseEndPanel);
        }

        private void CloseEndPanel()
        {
            if (_endPanel == null) return;

            Destroy(_endPanel.gameObject);
            _endPanel = null;
        }

        private void BackToMenu()
        {
            _online.Changed -= RefreshOnline;
            _online.Clear();
            AppFlow.Instance.GoToMain();
        }

        private void Update()
        {
            if (_online != null)
            {
                // The scene may still be running after the game was dropped.
                if (_online.Phase != OnlineGamePhase.None) ShowOnlineClocks();
                return;
            }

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
