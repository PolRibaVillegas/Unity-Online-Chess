using Chess.Core;
using ChessClient.App;
using ChessClient.Net;
using ChessClient.UI;
using System;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>
    /// The main menu: who is logged in, the search for an online match, the local game, the analysis
    /// board, the finished matches, the live matches, the leaderboard, the settings and logout. Without a login, only what does not need the server works.
    /// The search itself is in <see cref="MatchmakingClient"/>, which stays across scenes.
    /// </summary>
    public sealed class MainScreen : MonoBehaviour
    {
        // The texts at the top stay between the leaderboard and the live matches, also on a 16:10 screen.
        private const float TextWidth = 610f;

        private MatchmakingClient _matchmaking;
        private WatchedGame _watched;
        private LastGame _lastGame;
        private TextMeshProUGUI _who;
        private TextMeshProUGUI _status;
        private TextMeshProUGUI _notice;
        private Button _mainButton;
        private TextMeshProUGUI _mainButtonLabel;
        private Button _localButton;
        private Button _analysisButton;
        private Button _myGamesButton;
        private TextMeshProUGUI _myGamesCaption;
        private bool _hasLogin;

        // Real time, so the timer stays correct if the window loses focus and Unity pauses.
        private float _searchStartedAt;
        private bool _wasSearching;
        private bool _searchSoundPending;
        private int _shownSeconds = -1;

        private void Start()
        {
            RectTransform canvas = UiFactory.CreateCanvas("Canvas");
            HiveBackground.Create(canvas);
            var center = new Vector2(0.5f, 0.5f);

            _who = UiFactory.CreateLabel(canvas, "", 48f, center, new Vector2(0f, 260f), new Vector2(TextWidth, 100f));
            _status = UiFactory.CreateLabel(canvas, "", 36f, center, new Vector2(0f, 170f), new Vector2(TextWidth, 70f));
            _notice = UiFactory.CreateLabel(canvas, "", 30f, center, new Vector2(0f, 100f), new Vector2(TextWidth, 80f));
            _who.textWrappingMode = TextWrappingModes.NoWrap;
            UiFactory.ShrinkToFit(_who, 30f);
            UiFactory.ShrinkToFit(_status, 22f);
            UiFactory.ShrinkToFit(_notice, 20f);

            // Why the last match ended, if the player has just come back from it.
            _notice.text = AppFlow.Instance.TakeMatchNotice() ?? "";

            // One button that starts the search or cancels it, as the state allows.
            _mainButton = UiFactory.CreateButton(
                canvas, MatchmakingTexts.FindMatch, center, new Vector2(0f, 20f), OnMainButton);
            _mainButtonLabel = _mainButton.GetComponentInChildren<TextMeshProUGUI>();
            _localButton = UiFactory.CreateButton(
                canvas, "Play local game", center, new Vector2(0f, -60f), AppFlow.Instance.GoToGame);
            UiFactory.CreateButton(
                canvas, "Settings", center, new Vector2(0f, -140f), () => OptionsPanel.Open(canvas));
            // It does not change while this screen is open: a login that ends opens the login screen.
            _hasLogin = AppFlow.Instance.HasLogin;
            if (_hasLogin)
                UiFactory.CreateButton(canvas, "Log out", center, new Vector2(0f, -220f), AppFlow.Instance.LogOut);
            else
                UiFactory.CreateButton(canvas, "Log in", center, new Vector2(0f, -220f), AppFlow.Instance.GoToLogin);
            UiFactory.CreateButton(canvas, "Exit game", center, new Vector2(0f, -300f), AppFlow.Quit);
            CreateBoards(canvas);
            LeaderboardPanel.Create(canvas);
            LiveMatchesPanel.Create(canvas);
            if (_hasLogin) ConnectionPanel.Create(canvas);
            UiFactory.CreateVersionLabel(canvas);

            // These objects outlive this screen, so OnDestroy removes the handlers.
            _matchmaking = AppFlow.Instance.Matchmaking;
            _matchmaking.Changed += Refresh;
            _matchmaking.MatchEnded += OnMatchEnded;
            _watched = AppFlow.Instance.Watched;
            _watched.Changed += Refresh;
            _lastGame = AppFlow.Instance.LastGame;
            _lastGame.Changed += ShowLastGame;
            AppFlow.Instance.SessionUpdated += ShowPlayer;
            AppFlow.Instance.MatchNoticeChanged += ShowNotice;

            ShowPlayer();
            ShowLastGame();
            // Last, so that it covers everything else.
            if (AppFlow.Instance.TakeMyGamesRequest()) MyGamesPanel.Open(canvas);
        }

        // On the right, beside the buttons. The leaderboard is on the left.
        private void CreateBoards(RectTransform canvas)
        {
            const float margin = 40f;
            const float gap = 24f;
            _analysisButton = CreateBoard(
                canvas, "Analysis board", margin, AppFlow.Instance.GoToAnalysis, out TextMeshProUGUI _);
            float width = ((RectTransform)_analysisButton.transform).sizeDelta.x;
            _myGamesButton = CreateBoard(
                canvas, MyGamesTexts.Title, margin + width + gap, () => OnMyGamesBoard(canvas), out _myGamesCaption);
        }

        private static Button CreateBoard(
            RectTransform canvas, string name, float fromRight, UnityAction onClick, out TextMeshProUGUI caption)
        {
            const float squareSize = 39f;
            // From the middle of the screen, under the texts.
            const float top = 50f;
            var topRight = new Vector2(1f, 1f);
            var middleRight = new Vector2(1f, 0.5f);

            Button button = BoardButton.Create(
                canvas, name, StartPosition(), middleRight, Vector2.zero, squareSize, onClick);
            var board = (RectTransform)button.transform;
            board.pivot = topRight;
            board.anchoredPosition = new Vector2(-fromRight, top);

            caption = UiFactory.CreateLabel(
                canvas, name, 36f, middleRight, Vector2.zero, new Vector2(board.sizeDelta.x, 50f));
            caption.rectTransform.pivot = topRight;
            caption.rectTransform.anchoredPosition = new Vector2(-fromRight, top - board.sizeDelta.y - 5f);
            return button;
        }

        private static Board StartPosition() => GameState.NewGame(Variant.Standard).Board;

        // The list needs the server. Without it, there is still the last match.
        private void OnMyGamesBoard(RectTransform canvas)
        {
            if (_matchmaking.IsConnected)
            {
                MyGamesPanel.Open(canvas);
                return;
            }

            SavedGame last = _lastGame.Open();
            if (last != null) AppFlow.Instance.GoToSavedGame(last, fromList: false);
        }

        // The board shows how the last match ended, from the player's side.
        private void ShowLastGame()
        {
            if (_myGamesButton == null) return;

            SavedGame last = _lastGame.Open();
            last?.Line.GoToEnd();
            BoardButton.Show(
                _myGamesButton, last?.Line.Position.Board ?? StartPosition(), last?.MyColor ?? PlayerColor.White);
            Refresh();
        }

        private void OnDestroy()
        {
            if (_matchmaking != null)
            {
                _matchmaking.Changed -= Refresh;
                _matchmaking.MatchEnded -= OnMatchEnded;
            }

            if (_watched != null) _watched.Changed -= Refresh;
            if (_lastGame != null) _lastGame.Changed -= ShowLastGame;

            if (AppFlow.Instance != null)
            {
                AppFlow.Instance.SessionUpdated -= ShowPlayer;
                AppFlow.Instance.MatchNoticeChanged -= ShowNotice;
            }
        }

        // A notice that arrived while this screen is open, such as a result missed while away.
        private void ShowNotice()
        {
            string notice = AppFlow.Instance.TakeMatchNotice();
            if (_notice != null && notice != null) _notice.text = notice;
        }

        private void Update()
        {
            if (_matchmaking == null || _matchmaking.State != MatchmakingState.Searching) return;

            if (_searchSoundPending && Time.realtimeSinceStartup >= GameSounds.ButtonPressEnd)
            {
                _searchSoundPending = false;
                GameSounds.Play(GameSounds.SearchStart);
            }

            // The text only changes once a second.
            if ((int)(Time.realtimeSinceStartup - _searchStartedAt) != _shownSeconds) ShowStatus();
        }

        private void OnMainButton()
        {
            if (_matchmaking.CanSearch)
            {
                _notice.text = "";
                _matchmaking.Search();
            }
            else if (_matchmaking.CanCancel)
            {
                _matchmaking.Cancel();
            }
        }

        private void OnMatchEnded(MatchEndCause cause)
        {
            // Shown here, so the stored notice is not shown again later.
            AppFlow.Instance.TakeMatchNotice();
            if (_notice != null) _notice.text = MatchmakingTexts.MatchEnded(cause);
        }

        private void Refresh()
        {
            // The labels can already be gone while the game is closing.
            if (_status == null) return;

            bool searching = _matchmaking.State == MatchmakingState.Searching;
            if (searching && !_wasSearching) _searchStartedAt = Time.realtimeSinceStartup;
            // After the sound of the button, unless the search ends first.
            _searchSoundPending = searching && (_searchSoundPending || !_wasSearching);
            _wasSearching = searching;

            _mainButtonLabel.text = MatchmakingTexts.ButtonLabel(_matchmaking.State);
            // A match that was clicked opens in a moment, so nothing else may start.
            bool opening = _watched.Phase != WatchPhase.None;
            _mainButton.interactable = !opening && (_matchmaking.CanSearch || _matchmaking.CanCancel);

            // They change the scene, which must not happen under a search or a match.
            bool free = _matchmaking.State == MatchmakingState.Idle && !_matchmaking.IsBusy && !opening;
            _localButton.interactable = free;
            _analysisButton.interactable = free;
            _myGamesButton.interactable = free && (_matchmaking.IsConnected || _lastGame.Exists);
            _myGamesCaption.text = MyGamesTexts.BoardCaption(_matchmaking.IsConnected, _lastGame.Exists);

            ShowStatus();
        }

        private void ShowStatus()
        {
            if (!_hasLogin)
            {
                _status.text = MatchmakingTexts.NotLoggedIn;
                return;
            }

            float elapsed = Time.realtimeSinceStartup - _searchStartedAt;
            _shownSeconds = (int)elapsed;
            _status.text = MatchmakingTexts.Status(
                _matchmaking.State, _matchmaking.IsConnected, TimeSpan.FromSeconds(elapsed), _matchmaking.CurrentMatch);
        }

        private void ShowPlayer()
        {
            if (_who == null) return;

            // Null when playing offline, also while a saved login waits for the server, and when Play is
            // pressed directly in this scene.
            PlayerSession session = AppFlow.Instance.Session;
            _who.text = session == null ? "Playing offline" : session.Username + "  |  Elo " + session.Elo;
        }
    }
}
