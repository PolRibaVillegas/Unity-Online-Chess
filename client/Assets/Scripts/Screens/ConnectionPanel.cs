using ChessClient.App;
using ChessClient.Net;
using ChessClient.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>
    /// A small panel with the state of the server connection and the latency, and a button to
    /// reconnect once the retries ran out. It sits at the bottom of a screen's canvas.
    /// </summary>
    public sealed class ConnectionPanel : MonoBehaviour
    {
        private NetworkClient _network;
        private TextMeshProUGUI _status;
        private Button _reconnectButton;

        public static void Create(RectTransform canvas) =>
            canvas.gameObject.AddComponent<ConnectionPanel>().Build(canvas);

        private void Build(RectTransform canvas)
        {
            _network = AppFlow.Instance.Network;
            var bottom = new Vector2(0.5f, 0f);

            // Between the leaderboard and the analysis board. A long text takes two lines.
            _status = UiFactory.CreateLabel(canvas, "", 32f, bottom, new Vector2(0f, 120f), new Vector2(720f, 60f));
            _reconnectButton = UiFactory.CreateButton(
                canvas, "Reconnect", bottom, new Vector2(0f, 40f), _network.Reconnect);

            // The connection outlives this screen, so OnDestroy removes both.
            _network.StateChanged += OnStateChanged;
            _network.LatencyChanged += OnLatencyChanged;

            Refresh();
        }

        private void OnDestroy()
        {
            if (_network == null) return;

            _network.StateChanged -= OnStateChanged;
            _network.LatencyChanged -= OnLatencyChanged;
        }

        private void OnStateChanged(ConnectionState state) => Refresh();

        private void OnLatencyChanged(int milliseconds) => Refresh();

        private void Refresh()
        {
            // The labels can already be gone while the game is closing.
            if (_status == null) return;

            ConnectionState state = _network.State;
            string latency = _network.LatencyMs == null ? "" : $"  |  Latency {_network.LatencyMs} ms";
            _status.text = ConnectionTexts.Panel(state, _network.KeepReconnecting, _network.GaveUp) + latency;

            // While waiting, it skips the wait and starts the retry count over.
            _reconnectButton.interactable =
                state == ConnectionState.Disconnected || state == ConnectionState.WaitingToReconnect;
        }
    }
}
