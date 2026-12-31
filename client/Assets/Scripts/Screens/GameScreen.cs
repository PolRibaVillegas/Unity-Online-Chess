using System;
using Chess.Core;
using Chess.Protocol.Messages;
using ChessClient.App;
using ChessClient.Game;
using ChessClient.Net;
using ChessClient.UI;
using ChessClient.Views;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>
    /// Sets up the Game scene. Opened from the menu, it is a local game: board, controller, HUD and
    /// a local clock. Opened for an online match, it shows what OnlineGame holds, as the server
    /// decides it, the draw offers and the dialogs for resigning and for the end of the game. After
    /// the match, "View board" starts the replay of its moves, where other moves can be tried. Opened
    /// as the analysis board, both sides are moved freely, without clocks. Opened for a finished match
    /// from the list, it is only the replay. Opened to watch a match of other players, it follows that match
    /// and goes through its moves; other moves can be tried once it is over.
    /// It also keeps the camera framed.
    /// </summary>
    public sealed class GameScreen : MonoBehaviour
    {
        // Space around the board, in squares. The coordinates are at the sides and below it, and a
        // player bar is above it and another one below the coordinates.
        private const float SideMargin = 0.8f;
        private const float TopMargin = 0.8f;
        private const float BottomMargin = 1.4f;
        private const float TopBarDistance = 0.1f;
        private const float BottomBarDistance = 0.7f;
        private const double SecondsPerPlayer = 5 * 60;

        [Tooltip("Debug only: start from this position. Leave empty for a normal game.")]
        [SerializeField] private string startFen = "";

        private GameState _game;
        private BoardView _boardView;
        private GameController _controller;
        private Camera _camera;
        private RectTransform _canvas;
        private GameHud _hud;
        private PlayerBar _topBar;
        private PlayerBar _bottomBar;
        private string _whiteName = "White";
        private string _blackName = "Black";
        private LocalClock _clock;
        private int _firstMoveNumber;
        private readonly LowTimeAlarm _whiteLowTime = new LowTimeAlarm();
        private readonly LowTimeAlarm _blackLowTime = new LowTimeAlarm();

        // Only in an online match.
        private OnlineGame _online;
        private PromotionPicker _picker;
        private Button _resignButton;
        private Button _menuButton;
        private Button _drawButton;
        private TextMeshProUGUI _drawButtonLabel;
        private GameObject _offerBox;
        // Also while watching a match.
        private TextMeshProUGUI _awayText;
        private RectTransform _awayBox;
        private ViewerCount _viewers;

        // Only while watching a match.
        private WatchedGame _watched;
        private Button _stopButton;
        private Button _liveButton;
        private int _watchedMoves;
        private bool _watchEndShown;

        // Shown while the connection is being restored.
        private RectTransform _reconnectOverlay;
        private TextMeshProUGUI _reconnectDetail;
        private Button _retryButton;

        // The question on screen, if any, and whether it still makes sense to answer it.
        private RectTransform _confirmDialog;
        private Func<bool> _confirmAllowed;
        private RectTransform _endPanel;
        private bool _endShown;

        // On the analysis board, in a replay from the list and after "View board": the position that is shown comes from here.
        private MoveLine _line;
        // Only in a replay. Null if the times are not known.
        private ReplayClocks _replayClocks;
        private MoveExplorer _explorer;
        private Button _clearButton;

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

            bool watches = match == null && app.WatchRequested;
            if (watches && app.Watched.Line == null)
            {
                app.GoToMain();
                return;
            }

            // For a match, this only gives the board its size; the position comes from the server.
            _game = match == null && !watches && app.SavedGameRequested == null ? CreateGame() : GameState.NewGame();
            _firstMoveNumber = _game.FullmoveNumber;

            HiveBackground.CreateBehindBoard(_camera);
            _boardView = new GameObject(nameof(BoardView)).AddComponent<BoardView>();
            _boardView.Build(_game.Board.Width, _game.Board.Height);

            _canvas = UiFactory.CreateCanvas("Canvas");
            _topBar = new PlayerBar(_canvas, _game.Board.Width);
            _bottomBar = new PlayerBar(_canvas, _game.Board.Width);
            if (match != null) StartOnlineMatch(app, match);
            else if (watches) StartWatching(app);
            else if (app.SavedGameRequested != null) StartSavedGame(app, app.SavedGameRequested);
            else if (app.AnalysisRequested) StartAnalysis();
            else StartLocalGame();
        }

        private void StartLocalGame()
        {
            var topLeft = new Vector2(0f, 1f);
            UiFactory.CreateButton(_canvas, "Flip board", topLeft, new Vector2(30f, -30f), () => FlipBoard(_game));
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

        private void StartAnalysis()
        {
            _line = new MoveLine(_game.Variant, _game.ToFen(), extendsMain: true);
            _hud = new GameHud(_canvas, withClocks: false);
            _controller = new GameController(
                () => _line.Position, () => true, move => _line.TryMove(move), _boardView,
                new PromotionPicker(_canvas));

            MoveExplorer.CreateButton(_canvas, "Back to menu", -30f, AppFlow.Instance.GoToMain);
            MoveExplorer.CreateButton(_canvas, "Flip board", -120f, () => FlipBoard(_line.Position));
            _clearButton = MoveExplorer.CreateButton(_canvas, "Clear board", -210f, OpenClearDialog);
            _explorer = new MoveExplorer(_canvas, _line, _controller, _hud, "Back to main line", -300f, () =>
            {
                _hud.ShowStatus(_line.Position, _line.IsInSideLine ? "Side line" : null);
                ShowPlayers(_line.Position);
                _clearButton.interactable = HasMoves();
            });
        }

        private void StartSavedGame(AppFlow app, SavedGame saved)
        {
            _line = saved.Line;
            _replayClocks = saved.Clocks;
            _boardView.SetOrientation(saved.MyColor);

            // Both ratings are from before the match.
            string myName = (app.Session?.Username ?? "You") + " (Elo " + saved.Summary.Elo.Before + ")";
            string opponentName = saved.Summary.OpponentName + " (Elo " + saved.Summary.OpponentElo + ")";
            bool amWhite = saved.MyColor == PlayerColor.White;
            _whiteName = amWhite ? myName : opponentName;
            _blackName = amWhite ? opponentName : myName;

            _hud = new GameHud(_canvas, withClocks: _replayClocks != null);
            _controller = new GameController(
                () => _line.Position, () => true, move => _line.TryMove(move), _boardView,
                new PromotionPicker(_canvas));

            if (app.SavedGameIsFromList) MoveExplorer.CreateButton(_canvas, MyGamesTexts.Back, -30f, app.GoToMyGames);
            else MoveExplorer.CreateButton(_canvas, "Back to menu", -30f, app.GoToMain);
            MoveExplorer.CreateButton(_canvas, "Flip board", -120f, () =>
            {
                FlipBoard(_line.Position);
                ShowReplayClocks();
            });
            _explorer = new MoveExplorer(_canvas, _line, _controller, _hud, "Back to game", -210f, () =>
            {
                if (_line.IsInSideLine) _hud.ShowStatus(_line.Position, "Side line");
                else _hud.ShowText(saved.Status);
                ShowPlayers(_line.Position);
                ShowReplayClocks();
            });
        }

        private void StartWatching(AppFlow app)
        {
            _watched = app.Watched;
            _line = _watched.Line;
            _whiteName = _watched.White.Name + " (Elo " + _watched.White.Elo + ")";
            _blackName = _watched.Black.Name + " (Elo " + _watched.Black.Elo + ")";

            _hud = new GameHud(_canvas);
            _awayBox = CreateAwayBox();
            _viewers = new ViewerCount(_canvas);
            // During the match, only its own moves are shown.
            _controller = new GameController(
                () => _line.Position, () => _watched.Phase == WatchPhase.Over, move => _line.TryMove(move),
                _boardView, new PromotionPicker(_canvas));

            _stopButton = MoveExplorer.CreateButton(_canvas, WatchTexts.Stop, -30f, app.StopWatching);
            MoveExplorer.CreateButton(_canvas, "Flip board", -120f, () =>
            {
                FlipBoard(_line.Position);
                ShowWatchedDetails();
            });
            // Side lines only exist after the match, so this and "Back to game" are never there together.
            _liveButton = MoveExplorer.CreateButton(_canvas, WatchTexts.BackToLive, -210f, () =>
            {
                _line.GoToMainLine(_line.MainLine.Count);
                _explorer.Show();
            });
            _explorer = new MoveExplorer(_canvas, _line, _controller, _hud, "Back to game", -210f, ShowWatchedPosition);

            _watchedMoves = _line.MainLine.Count;
            _watched.Changed += RefreshWatched;
            RefreshWatched();
        }

        private void ShowWatchedPosition()
        {
            ShowPlayers(_line.Position);
            ShowWatchedDetails();
        }

        private void RefreshWatched()
        {
            // None: this screen is about to be left. The button can be gone while the game is closing.
            if (_watched.Phase == WatchPhase.None || _stopButton == null) return;

            bool ends = _watched.Phase == WatchPhase.Over && !_watchEndShown;
            if (_watchedMoves != _line.MainLine.Count)
            {
                _watchedMoves = _line.MainLine.Count;
                _explorer.ShowExtended();
            }

            _viewers.Show(_watched.Viewers);
            ShowWatchedDetails();
            if (!ends) return;

            _watchEndShown = true;
            _stopButton.GetComponentInChildren<TextMeshProUGUI>().text = OnlineGameTexts.BackToMenu;
            // A checkmate already has its own sound, if the viewer saw it.
            if (_watched.Reason != GameOverReasons.Checkmate || !_watched.IsAtNewest)
                _boardView.WhenSettled(() => GameSounds.Play(GameSounds.GameEnd));
        }

        // Everything that also changes with the time, so it is called every frame too.
        private void ShowWatchedDetails()
        {
            _liveButton.gameObject.SetActive(_watched.Phase == WatchPhase.Watching && !_watched.IsAtNewest);

            if (_line.IsInSideLine)
            {
                _hud.ShowStatus(_line.Position, "Side line");
            }
            else
            {
                NetworkClient network = AppFlow.Instance.Network;
                _hud.ShowText(WatchTexts.Status(_watched, OnlineGameTexts.ReconnectingDetail(
                    network.State, network.Retry, network.SecondsUntilRetry)));
            }

            PlayerColor? running = _watched.RunningClock;
            string grace = running.HasValue
                ? OnlineGameTexts.Grace(_watched.GraceSecondsLeft(running.Value))
                : null;
            _hud.ShowClocks(
                _watched.SecondsLeft(PlayerColor.White), _watched.SecondsLeft(PlayerColor.Black),
                running, _boardView.Orientation, grace);

            string away = WatchTexts.Away(_watched);
            _awayBox.gameObject.SetActive(away != null);
            if (away != null) _awayText.text = away;
        }

        // A side line needs a move of the main line to replace, so there is none without a main line.
        private bool HasMoves() => _line.MainLine.Count > 0;

        private void OpenClearDialog() =>
            OpenConfirmDialog("Remove all the moves?", "Clear board", OnlineGameTexts.Cancel, HasMoves, () =>
            {
                _line.Clear();
                _explorer.Show();
            });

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
            _drawButton = UiFactory.CreateButton(
                _canvas, OnlineGameTexts.OfferDraw, topLeft, new Vector2(30f, -120f), OpenDrawDialog);
            _drawButtonLabel = _drawButton.GetComponentInChildren<TextMeshProUGUI>();

            PlayerSession me = app.Session;
            string myName = me == null ? "You" : me.Username + " (Elo " + me.Elo + ")";
            string opponentName = match.OpponentName + " (Elo " + match.OpponentElo + ")";
            bool amWhite = _online.MyColor == PlayerColor.White;
            _whiteName = amWhite ? myName : opponentName;
            _blackName = amWhite ? opponentName : myName;
            _hud = new GameHud(_canvas);
            // Made before any dialog is opened, so the dialogs cover it.
            _offerBox = CreateOfferBox();
            _awayBox = CreateAwayBox();
            _viewers = new ViewerCount(_canvas);
            _picker = new PromotionPicker(_canvas);
            _controller = new GameController(
                () => ShownPosition, () => _line != null || _online.CanMove,
                move => _line != null
                    ? _line.TryMove(move)
                    : _online.TryMove(move.From, move.To, move.Promotion),
                _boardView, _picker);

            _online.Changed += RefreshOnline;
            RefreshOnline();
        }

        private void OnDestroy()
        {
            if (_online != null) _online.Changed -= RefreshOnline;
            if (_watched != null) _watched.Changed -= RefreshWatched;
        }

        private void RefreshOnline()
        {
            // None: the game was dropped and the screen is about to be left. The other check is
            // for a game that is closing, when the buttons can already be gone.
            if (_online.Phase == OnlineGamePhase.None || _resignButton == null) return;

            bool over = _online.Phase == OnlineGamePhase.Over;

            _controller.Refresh();
            ShowOnlineStatus();
            if (_line != null) _hud.ShowReplay(_line);
            else if (_online.Position != null) _hud.ShowMoves(_online.Position.History, _online.FirstMoveNumber);
            ShowPlayers(ShownPosition);
            ShowOnlineClocks();

            _resignButton.gameObject.SetActive(!over);
            _resignButton.interactable = _online.CanResign;
            _menuButton.gameObject.SetActive(over);
            _drawButton.gameObject.SetActive(!over);
            _drawButton.interactable = _online.CanOfferDraw;
            _drawButtonLabel.text = OnlineGameTexts.DrawButton(_online);
            _offerBox.SetActive(_online.CanAnswerDraw);
            _viewers.Show(_online.Viewers);
            if (_confirmDialog != null && !_confirmAllowed()) CloseConfirmDialog();

            if (_online.IsReconnecting && _reconnectOverlay == null) OpenReconnectOverlay();
            else if (!_online.IsReconnecting) CloseReconnectOverlay();
            ShowConnectionDetails();

            // Once: "View board" replaces it with the replay.
            if (over && !_endShown) OpenEndPanel();
        }

        // Lighter than the dialogs, so the board and the clocks stay readable under it. It is made last,
        // so it covers everything else and blocks the board.
        private void OpenReconnectOverlay()
        {
            _reconnectOverlay = UiFactory.CreateOverlay(_canvas, "Reconnecting");
            _reconnectOverlay.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f);

            var center = new Vector2(0.5f, 0.5f);
            UiFactory.CreateLabel(
                _reconnectOverlay, OnlineGameTexts.Reconnecting, 56f, center, new Vector2(0f, 170f),
                new Vector2(900f, 80f));
            _reconnectDetail = UiFactory.CreateLabel(
                _reconnectOverlay, "", 36f, center, new Vector2(0f, 100f), new Vector2(900f, 60f));
            _retryButton = UiFactory.CreateButton(
                _reconnectOverlay, OnlineGameTexts.RetryNow, center, new Vector2(0f, 10f),
                AppFlow.Instance.Network.Reconnect);
            UiFactory.CreateButton(
                _reconnectOverlay, OnlineGameTexts.BackToMenu, center, new Vector2(0f, -80f),
                AppFlow.Instance.LeaveMatch);
            UiFactory.CreateLabel(
                _reconnectOverlay, OnlineGameTexts.LeaveWarning, 28f, center, new Vector2(0f, -160f),
                new Vector2(1100f, 60f));
        }

        private void CloseReconnectOverlay()
        {
            if (_reconnectOverlay == null) return;

            Destroy(_reconnectOverlay.gameObject);
            _reconnectOverlay = null;
            _reconnectDetail = null;
            _retryButton = null;
        }

        // Counted down every frame: the retry wait and the opponent's time to return.
        private void ShowConnectionDetails()
        {
            string away = OnlineGameTexts.OpponentAway(_online.OpponentReturnSecondsLeft);
            _awayBox.gameObject.SetActive(away != null);
            if (away != null)
            {
                _awayText.text = away;
                // Above the draw offer box when both are shown (it is 290 high, 30 from the bottom).
                _awayBox.anchoredPosition =
                    new Vector2(30f, _offerBox.activeSelf ? 330f : 30f);
            }

            if (_reconnectOverlay == null) return;

            NetworkClient network = AppFlow.Instance.Network;
            _reconnectDetail.text = OnlineGameTexts.ReconnectingDetail(
                network.State, network.Retry, network.SecondsUntilRetry);
            _retryButton.interactable = network.State == ConnectionState.WaitingToReconnect;
        }

        private void ShowReplayClocks()
        {
            if (_replayClocks == null) return;

            _hud.ShowClocks(
                _replayClocks.SecondsLeft(PlayerColor.White, _line),
                _replayClocks.SecondsLeft(PlayerColor.Black, _line), null, _boardView.Orientation);
        }

        private void ShowOnlineClocks()
        {
            if (_replayClocks != null)
            {
                ShowReplayClocks();
                return;
            }

            PlayerColor? running = _online.RunningClock;
            string grace = running.HasValue
                ? OnlineGameTexts.Grace(_online.GraceSecondsLeft(running.Value))
                : null;

            _hud.ShowClocks(
                _online.SecondsLeft(PlayerColor.White), _online.SecondsLeft(PlayerColor.Black),
                running, _boardView.Orientation, grace);
        }

        // A small box beside the board, which stays usable.
        private GameObject CreateOfferBox()
        {
            var bottomLeft = Vector2.zero;
            Image box = UiFactory.CreateFrame(
                _canvas, "Draw offer", bottomLeft, new Vector2(30f, 30f), new Vector2(360f, 290f));

            var rect = (RectTransform)box.transform;
            var center = new Vector2(0.5f, 0.5f);
            UiFactory.CreateLabel(
                rect, OnlineGameTexts.OpponentOffersDraw, 34f, center, new Vector2(0f, 80f),
                new Vector2(340f, 100f)).color = Theme.Accent;
            UiFactory.CreateButton(
                rect, OnlineGameTexts.Accept, center, new Vector2(0f, -15f), () => _online.AcceptDraw());
            UiFactory.CreateButton(
                rect, OnlineGameTexts.Decline, center, new Vector2(0f, -95f), () => _online.DeclineDraw());

            box.gameObject.SetActive(false);
            return box.gameObject;
        }

        // In the bottom-left corner, which is free unless the opponent offers a draw.
        private RectTransform CreateAwayBox()
        {
            Image box = UiFactory.CreateFrame(
                _canvas, "Player away", Vector2.zero, new Vector2(30f, 30f), new Vector2(360f, 130f));

            var rect = (RectTransform)box.transform;
            _awayText = UiFactory.CreateLabel(
                rect, "", 32f, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(340f, 120f));
            _awayText.color = Theme.Accent;

            box.gameObject.SetActive(false);
            return rect;
        }

        private void OpenResignDialog() =>
            OpenConfirmDialog(
                OnlineGameTexts.ResignQuestion, OnlineGameTexts.Resign, OnlineGameTexts.KeepPlaying,
                () => _online.CanResign, () => _online.Resign());

        private void OpenDrawDialog() =>
            OpenConfirmDialog(
                OnlineGameTexts.OfferDrawQuestion, OnlineGameTexts.Offer, OnlineGameTexts.Cancel,
                () => _online.CanOfferDraw, () => _online.OfferDraw());

        private void OpenConfirmDialog(
            string question, string confirmText, string cancelText, Func<bool> allowed, Action confirm)
        {
            if (!allowed() || _confirmDialog != null) return;

            _confirmAllowed = allowed;
            _confirmDialog = UiFactory.CreateOverlay(_canvas, "Confirm dialog");
            var center = new Vector2(0.5f, 0.5f);
            UiFactory.CreateLabel(
                _confirmDialog, question, 48f, center, new Vector2(0f, 90f), new Vector2(700f, 80f));
            UiFactory.CreateButton(_confirmDialog, confirmText, center, Vector2.zero, () =>
            {
                CloseConfirmDialog();
                confirm();
            });
            UiFactory.CreateButton(
                _confirmDialog, cancelText, center, new Vector2(0f, -90f), CloseConfirmDialog);
        }

        private void CloseConfirmDialog()
        {
            if (_confirmDialog == null) return;

            Destroy(_confirmDialog.gameObject);
            _confirmDialog = null;
            _confirmAllowed = null;
        }

        private void OpenEndPanel()
        {
            _endShown = true;
            // A checkmate already has its own sound.
            if (_online.Reason != GameOverReasons.Checkmate)
                _boardView.WhenSettled(() => GameSounds.Play(GameSounds.GameEnd));

            _endPanel = UiFactory.CreateOverlay(_canvas, "End of game");
            var center = new Vector2(0.5f, 0.5f);
            UiFactory.CreateLabel(
                _endPanel, OnlineGameTexts.Title(_online), 64f, center, new Vector2(0f, 150f),
                new Vector2(900f, 90f));
            UiFactory.CreateLabel(
                _endPanel, OnlineGameTexts.Reason(_online.Reason), 40f, center, new Vector2(0f, 60f),
                new Vector2(900f, 110f));
            UiFactory.CreateLabel(
                _endPanel, OnlineGameTexts.Elo(_online.MyElo), 40f, center, new Vector2(0f, -30f),
                new Vector2(900f, 60f));
            UiFactory.CreateButton(
                _endPanel, OnlineGameTexts.BackToMenu, center, new Vector2(0f, -120f), BackToMenu);
            UiFactory.CreateButton(
                _endPanel, OnlineGameTexts.ViewBoard, center, new Vector2(0f, -210f), StartReplay);
        }

        // Only in an online match. Null before the server has sent the position.
        private GameState ShownPosition => _line != null ? _line.Position : _online.Position;

        private void StartReplay()
        {
            if (_endPanel == null) return;

            Destroy(_endPanel.gameObject);
            _endPanel = null;

            // The match can end before its position arrives.
            _line = _online.CreateReplay();
            if (_line == null) return;

            _replayClocks = _online.CreateReplayClocks();

            // Where the draw button was.
            MoveExplorer.CreateButton(_canvas, "Flip board", -120f, () => FlipBoard(ShownPosition));
            _explorer = new MoveExplorer(_canvas, _line, _controller, _hud, "Back to game", -210f, () =>
            {
                ShowOnlineStatus();
                ShowPlayers(ShownPosition);
            });
        }

        // The result belongs to the match, so a side line shows its own status.
        private void ShowOnlineStatus()
        {
            if (_line != null && _line.IsInSideLine) _hud.ShowStatus(_line.Position, "Side line");
            else _hud.ShowText(OnlineGameTexts.Status(_online));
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
                if (_online.Phase != OnlineGamePhase.None && _resignButton != null)
                {
                    ShowOnlineClocks();
                    ShowConnectionDetails();
                    _explorer?.ReadKeys();
                }

                if (_online.Phase == OnlineGamePhase.Playing)
                    CheckLowTime(_online.MyColor, _online.SecondsLeft(_online.MyColor));

                return;
            }

            if (_watched != null)
            {
                // The scene may still be running after the match was left.
                if (_watched.Phase == WatchPhase.None || _stopButton == null) return;

                ShowWatchedDetails();
                _explorer.ReadKeys();
                return;
            }

            // The keys are not for the board while a question is on screen.
            if (_confirmDialog == null) _explorer?.ReadKeys();

            if (_clock == null) return;

            UpdateClock();
            CheckLowTime(PlayerColor.White, _clock.Remaining(PlayerColor.White));
            CheckLowTime(PlayerColor.Black, _clock.Remaining(PlayerColor.Black));
            _hud.ShowClocks(
                _clock.Remaining(PlayerColor.White), _clock.Remaining(PlayerColor.Black),
                _clock.Running, _boardView.Orientation);
        }

        private void CheckLowTime(PlayerColor color, double secondsLeft)
        {
            LowTimeAlarm alarm = color == PlayerColor.White ? _whiteLowTime : _blackLowTime;
            if (alarm.Rings(secondsLeft)) GameSounds.Play(GameSounds.LowTime);
        }

        private void OnPositionChanged()
        {
            // Updated right away, so the time up to this move is charged to the player who made it.
            UpdateClock();
            _hud.ShowStatus(_game);
            _hud.ShowMoves(_game.History, _firstMoveNumber);
            ShowPlayers(_game);
        }

        private void FlipBoard(GameState position)
        {
            _boardView.Flip();
            ShowPlayers(position);
        }

        // Each bar is on the same side as its player's pieces. The position is null until the
        // server has sent it.
        private void ShowPlayers(GameState position)
        {
            MaterialBalance balance = position == null ? null : new MaterialBalance(position.Board);
            PlayerColor bottom = _boardView.Orientation;
            ShowPlayer(_bottomBar, bottom, balance);
            ShowPlayer(_topBar, bottom.Opponent(), balance);
        }

        private void ShowPlayer(PlayerBar bar, PlayerColor color, MaterialBalance balance)
        {
            string name = color == PlayerColor.White ? _whiteName : _blackName;
            bar.Show(
                name, balance?.ExtraPieces(color) ?? Array.Empty<PieceType>(), color.Opponent(),
                balance?.Lead(color) ?? 0);
        }

        // Real time, so the clock stays correct if the window loses focus and Unity pauses.
        private void UpdateClock()
        {
            _clock.Update(Time.realtimeSinceStartupAsDouble, _game.IsOver ? (PlayerColor?)null : _game.SideToMove);
        }

        private void LateUpdate()
        {
            if (_topBar == null || _camera == null) return;

            float boardTop = _game.Board.Height / 2f;
            float halfWidth = _game.Board.Width / 2f + SideMargin;
            float halfHeight = boardTop + (TopMargin + BottomMargin) / 2f;

            // The share of the screen width left for the board between the two side columns.
            float free = Mathf.Max(0.2f, 1f - 2f * GameHud.SideWidth / _canvas.rect.width);
            _camera.orthographicSize = Mathf.Max(halfHeight, halfWidth / (_camera.aspect * free));

            // More space is needed below the board than above it.
            float middle = (TopMargin - BottomMargin) / 2f;
            Vector3 position = _camera.transform.position;
            _camera.transform.position = new Vector3(position.x, middle, position.z);

            // The bars are on the canvas, so they are moved to where the camera shows the board.
            float squareSize = _canvas.rect.height / (2f * _camera.orthographicSize);
            float topBar = boardTop + TopBarDistance + PlayerBar.Height / 2f;
            float bottomBar = -boardTop - BottomBarDistance - PlayerBar.Height / 2f;
            _topBar.Place(new Vector2(0f, (topBar - middle) * squareSize), squareSize);
            _bottomBar.Place(new Vector2(0f, (bottomBar - middle) * squareSize), squareSize);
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
