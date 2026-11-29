using System;
using ChessClient.App;
using ChessClient.Net;
using ChessClient.UI;
using Chess.Protocol;
using Chess.Protocol.Messages;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ChessClient.Screens
{
    /// <summary>
    /// A temporary panel for checking the connection: its state, the latency and an echo test.
    /// It sits at the bottom of a screen's canvas.
    /// </summary>
    public sealed class ConnectionPanel : MonoBehaviour
    {
        private NetworkClient _network;
        private TextMeshProUGUI _status;
        private TextMeshProUGUI _result;
        private Button _echoButton;
        private Button _reconnectButton;
        private IDisposable _echoReplies;
        private IDisposable _errors;
        private string _echoId;

        public static void Create(RectTransform canvas) =>
            canvas.gameObject.AddComponent<ConnectionPanel>().Build(canvas);

        private void Build(RectTransform canvas)
        {
            _network = AppFlow.Instance.Network;
            var bottom = new Vector2(0.5f, 0f);

            _status = UiFactory.CreateLabel(canvas, "", 32f, bottom, new Vector2(0f, 200f), new Vector2(1400f, 60f));
            _echoButton = UiFactory.CreateButton(canvas, "Send echo", bottom, new Vector2(-180f, 115f), SendEcho);
            _reconnectButton = UiFactory.CreateButton(
                canvas, "Reconnect", bottom, new Vector2(180f, 115f), _network.Reconnect);
            _result = UiFactory.CreateLabel(canvas, "", 28f, bottom, new Vector2(0f, 20f), new Vector2(1400f, 80f));

            // The connection outlives this screen, so OnDestroy removes all of these.
            _network.StateChanged += OnStateChanged;
            _network.LatencyChanged += OnLatencyChanged;
            _echoReplies = _network.Messages.On<EchoPayload>(MessageTypes.EchoReply, OnEchoReply);
            _errors = _network.Messages.On<ErrorPayload>(MessageTypes.Error, OnError);

            Refresh();
        }

        private void OnDestroy()
        {
            if (_network == null) return;

            _network.StateChanged -= OnStateChanged;
            _network.LatencyChanged -= OnLatencyChanged;
            _echoReplies?.Dispose();
            _errors?.Dispose();
        }

        private void SendEcho()
        {
            string text = "Hello from Unity at " + DateTime.Now.ToString("HH:mm:ss");
            _echoId = _network.Send(MessageTypes.Echo, new EchoPayload { Text = text });
            _result.text = _echoId == null ? "Not connected: nothing was sent." : "Waiting for the echo...";
        }

        private void OnEchoReply(EchoPayload reply, MessageEnvelope envelope)
        {
            if (envelope.Id == _echoId) _result.text = "Echo reply: " + reply.Text;
        }

        private void OnError(ErrorPayload error, MessageEnvelope envelope) =>
            _result.text = $"Server error ({error.Code}): {error.Message}";

        private void OnStateChanged(ConnectionState state)
        {
            // A reply to an earlier request cannot arrive on a new connection.
            if (state != ConnectionState.Connected) _result.text = "";
            Refresh();
        }

        private void OnLatencyChanged(int milliseconds) => Refresh();

        private void Refresh()
        {
            // The labels can already be gone while the game is closing.
            if (_status == null) return;

            ConnectionState state = _network.State;
            string latency = _network.LatencyMs == null ? "" : $"  |  Latency {_network.LatencyMs} ms";
            _status.text = "Server: " + Describe(state) + latency;

            _echoButton.interactable = state == ConnectionState.Connected;
            // While waiting, it skips the wait and starts the retry count over.
            _reconnectButton.interactable =
                state == ConnectionState.Disconnected || state == ConnectionState.WaitingToReconnect;
        }

        private static string Describe(ConnectionState state)
        {
            switch (state)
            {
                case ConnectionState.Connected: return "Connected";
                case ConnectionState.Connecting: return "Connecting...";
                case ConnectionState.WaitingToReconnect: return "Waiting to reconnect";
                default: return "Disconnected";
            }
        }
    }
}
