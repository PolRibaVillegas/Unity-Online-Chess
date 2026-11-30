using ChessClient.App;
using ChessClient.Net;
using ChessClient.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>
    /// First scene of a build. Without a saved login it goes straight to the login screen.
    /// With one, it waits here until the server accepts it. <see cref="AppFlow"/> then changes
    /// the scene, also when the server refuses it.
    /// </summary>
    public sealed class BootScreen : MonoBehaviour
    {
        private NetworkClient _network;
        private TextMeshProUGUI _status;
        private Button _retry;

        private void Start()
        {
            AppFlow app = AppFlow.Instance;
            if (!app.TryRestoreLogin())
            {
                app.GoToLogin();
                return;
            }

            RectTransform canvas = UiFactory.CreateCanvas("Canvas");
            var center = new Vector2(0.5f, 0.5f);
            _status = UiFactory.CreateLabel(
                canvas, "Logging in...", 40f, center, new Vector2(0f, 100f), new Vector2(1400f, 120f));
            _retry = UiFactory.CreateButton(
                canvas, "Retry now", center, new Vector2(-180f, -50f), app.Network.Reconnect);
            _retry.interactable = false;
            UiFactory.CreateButton(canvas, "Use another account", center, new Vector2(180f, -50f), app.LogOut);

            _network = app.Network;
            _network.StateChanged += OnStateChanged;
        }

        private void OnDestroy()
        {
            if (_network != null) _network.StateChanged -= OnStateChanged;
        }

        private void OnStateChanged(ConnectionState state)
        {
            // The labels can already be gone while the game is closing.
            if (_status == null) return;

            switch (state)
            {
                case ConnectionState.WaitingToReconnect:
                    _status.text = "Could not log in yet. Trying again...";
                    break;

                // After the retries ran out. A refused login leaves this screen right away.
                case ConnectionState.Disconnected:
                    _status.text = "Could not log in to the server. Your saved login was kept.";
                    break;

                default:
                    _status.text = "Logging in...";
                    break;
            }

            _retry.interactable =
                state == ConnectionState.Disconnected || state == ConnectionState.WaitingToReconnect;
        }
    }
}
