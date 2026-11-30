using ChessClient.App;
using ChessClient.UI;
using TMPro;
using UnityEngine;

namespace ChessClient.Screens
{
    /// <summary>Stub. Phase 5 adds matchmaking.</summary>
    public sealed class MainScreen : MonoBehaviour
    {
        private TextMeshProUGUI _who;

        private void Start()
        {
            RectTransform canvas = UiFactory.CreateCanvas("Canvas");
            var center = new Vector2(0.5f, 0.5f);

            _who = UiFactory.CreateLabel(canvas, "", 48f, center, new Vector2(0f, 150f), new Vector2(900f, 100f));
            AppFlow.Instance.SessionUpdated += ShowPlayer;
            ShowPlayer();

            UiFactory.CreateButton(canvas, "Play local game", center, Vector2.zero, AppFlow.Instance.GoToGame);
            UiFactory.CreateButton(canvas, "Log out", center, new Vector2(0f, -100f), AppFlow.Instance.LogOut);
            ConnectionPanel.Create(canvas);
        }

        private void OnDestroy()
        {
            if (AppFlow.Instance != null) AppFlow.Instance.SessionUpdated -= ShowPlayer;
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
