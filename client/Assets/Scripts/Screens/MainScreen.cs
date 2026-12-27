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
    /// The main menu: who is logged in, the search for an online match, the local game and logout.
    /// The search itself is in <see cref="MatchmakingClient"/>, which stays across scenes.
    /// </summary>
    public sealed class MainScreen : MonoBehaviour
    {
        private MatchmakingClient _matchmaking;
        private TextMeshProUGUI _who;
        private TextMeshProUGUI _status;
        private TextMeshProUGUI _notice;
        private Button _mainButton;
        private TextMeshProUGUI _mainButtonLabel;
        private Button _localButton;

        // Real time, so the timer stays correct if the window loses focus and Unity pauses.
        private float _searchStartedAt;
        private bool _wasSearching;
        private int _shownSeconds = -1;

        private void Start()
        {
            RectTransform canvas = UiFactory.CreateCanvas("Canvas");
            HiveBackground.Create(canvas);
            var center = new Vector2(0.5f, 0.5f);

            _who = UiFactory.CreateLabel(canvas, "", 48f, center, new Vector2(0f, 260f), new Vector2(900f, 100f));
            _status = UiFactory.CreateLabel(canvas, "", 36f, center, new Vector2(0f, 170f), new Vector2(1500f, 70f));
            _notice = UiFactory.CreateLabel(canvas, "", 30f, center, new Vector2(0f, 110f), new Vector2(1700f, 50f));

            // Why the last match ended, if the player has just come back from it.
            _notice.text = AppFlow.Instance.TakeMatchNotice() ?? "";

            // One button that starts the search or cancels it, as the state allows.
            _mainButton = UiFactory.CreateButton(
                canvas, MatchmakingTexts.FindMatch, center, new Vector2(0f, 20f), OnMainButton);
            _mainButtonLabel = _mainButton.GetComponentInChildren<TextMeshProUGUI>();
            _localButton = UiFactory.CreateButton(
                canvas, "Play local game", center, new Vector2(0f, -70f), AppFlow.Instance.GoToGame);
            UiFactory.CreateButton(canvas, "Log out", center, new Vector2(0f, -160f), AppFlow.Instance.LogOut);
            UiFactory.CreateButton(canvas, "Exit game", center, new Vector2(0f, -250f), AppFlow.Quit);
            ConnectionPanel.Create(canvas);
            UiFactory.CreateVersionLabel(canvas);

            // These objects outlive this screen, so OnDestroy removes the handlers.
            _matchmaking = AppFlow.Instance.Matchmaking;
            _matchmaking.Changed += Refresh;
            _matchmaking.MatchEnded += OnMatchEnded;
            AppFlow.Instance.SessionUpdated += ShowPlayer;
            AppFlow.Instance.MatchNoticeChanged += ShowNotice;

            ShowPlayer();
            Refresh();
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
            _wasSearching = searching;

            _mainButtonLabel.text = MatchmakingTexts.ButtonLabel(_matchmaking.State);
            _mainButton.interactable = _matchmaking.CanSearch || _matchmaking.CanCancel;

            // The local game is a scene change, which must not happen under a search or a match.
            _localButton.interactable = _matchmaking.State == MatchmakingState.Idle && !_matchmaking.IsBusy;

            ShowStatus();
        }

        private void ShowStatus()
        {
            float elapsed = Time.realtimeSinceStartup - _searchStartedAt;
            _shownSeconds = (int)elapsed;
            _status.text = MatchmakingTexts.Status(
                _matchmaking.State, _matchmaking.IsConnected, TimeSpan.FromSeconds(elapsed), _matchmaking.CurrentMatch);
        }

        private void ShowPlayer()
        {
            if (_who == null) return;

            // The session is null when Play is pressed directly in this scene.
            PlayerSession session = AppFlow.Instance.Session;
            _who.text = session == null ? "Not logged in" : session.Username + "  |  Elo " + session.Elo;
        }
    }
}
