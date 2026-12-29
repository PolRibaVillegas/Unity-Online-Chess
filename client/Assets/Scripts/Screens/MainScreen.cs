using Chess.Core;
using ChessClient.App;
using ChessClient.Net;
using ChessClient.UI;
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>
    /// The main menu: who is logged in, the search for an online match, the local game, the analysis
    /// board, the leaderboard, the settings and logout. Without a login, only what does not need the server works.
    /// The search itself is in <see cref="MatchmakingClient"/>, which stays across scenes.
    /// </summary>
    public sealed class MainScreen : MonoBehaviour
    {
        // The texts at the top stay between the leaderboard and the right side.
        private const float TextWidth = 720f;

        private MatchmakingClient _matchmaking;
        private TextMeshProUGUI _who;
        private TextMeshProUGUI _status;
        private TextMeshProUGUI _notice;
        private Button _mainButton;
        private TextMeshProUGUI _mainButtonLabel;
        private Button _localButton;
        private Button _analysisButton;
        private Button _myGamesButton;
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
            CreateAnalysisBoard(canvas);
            LeaderboardPanel.Create(canvas);
            _myGamesButton = UiFactory.CreateButton(
                canvas, MyGamesTexts.Title, new Vector2(1f, 0.5f), new Vector2(-136f, 120f),
                () => MyGamesPanel.Open(canvas));
            if (_hasLogin) ConnectionPanel.Create(canvas);
            UiFactory.CreateVersionLabel(canvas);

            // These objects outlive this screen, so OnDestroy removes the handlers.
            _matchmaking = AppFlow.Instance.Matchmaking;
            _matchmaking.Changed += Refresh;
            _matchmaking.MatchEnded += OnMatchEnded;
            AppFlow.Instance.SessionUpdated += ShowPlayer;
            AppFlow.Instance.MatchNoticeChanged += ShowNotice;

            ShowPlayer();
            Refresh();
            // Last, so that it covers everything else.
            if (AppFlow.Instance.TakeMyGamesRequest()) MyGamesPanel.Open(canvas);
        }

        // On the right. The leaderboard is on the left.
        private void CreateAnalysisBoard(RectTransform canvas)
        {
            const float squareSize = 57f;
            const float margin = 60f;
            const float top = 70f;
            var topRight = new Vector2(1f, 1f);
            var middleRight = new Vector2(1f, 0.5f);

            _analysisButton = BoardButton.Create(
                canvas, "Analysis board", Variant.Standard, middleRight, Vector2.zero, squareSize,
                AppFlow.Instance.GoToAnalysis);
            var board = (RectTransform)_analysisButton.transform;
            board.pivot = topRight;
            board.anchoredPosition = new Vector2(-margin, top);

            TextMeshProUGUI caption = UiFactory.CreateLabel(
                canvas, "Analysis board", 36f, middleRight, Vector2.zero, new Vector2(board.sizeDelta.x, 50f));
            caption.rectTransform.pivot = topRight;
            caption.rectTransform.anchoredPosition = new Vector2(-margin, top - board.sizeDelta.y - 5f);
        }

        private void OnDestroy()
        {
            if (_matchmaking != null)
            {
                _matchmaking.Changed -= Refresh;
                _matchmaking.MatchEnded -= OnMatchEnded;
            }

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
            _mainButton.interactable = _matchmaking.CanSearch || _matchmaking.CanCancel;

            // Both change the scene, which must not happen under a search or a match.
            bool free = _matchmaking.State == MatchmakingState.Idle && !_matchmaking.IsBusy;
            _localButton.interactable = free;
            _analysisButton.interactable = free;
            _myGamesButton.interactable = free && _matchmaking.IsConnected;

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
