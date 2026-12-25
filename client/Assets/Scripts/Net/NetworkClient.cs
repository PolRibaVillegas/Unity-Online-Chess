using System;
using System.Globalization;
using Chess.Protocol;
using UnityEngine;

namespace ChessClient.Net
{
    /// <summary>
    /// The game's connection to the server. It lives on the AppFlow object, so it survives
    /// scene changes. The network runs in the background; this component moves what happens
    /// there to the main thread, so every event and handler here may use Unity APIs.
    /// Use it from the main thread only.
    /// </summary>
    public sealed class NetworkClient : MonoBehaviour
    {
        private ServerConnection _connection;
        private string _address;
        private string _token;
        private long _lastRequestId;
        private bool _keepReconnecting;

        public ConnectionState State { get; private set; } = ConnectionState.Disconnected;

        /// <summary>
        /// On during a match: retry every 2 seconds with no limit (see
        /// <see cref="ServerConnection.KeepReconnecting"/>). It also applies to later connections.
        /// </summary>
        public bool KeepReconnecting
        {
            get => _keepReconnecting;
            set
            {
                _keepReconnecting = value;
                if (_connection != null) _connection.KeepReconnecting = value;
            }
        }

        /// <summary>While <see cref="ConnectionState.WaitingToReconnect"/>: the number of the coming retry.</summary>
        public int Retry { get; private set; }

        /// <summary>While <see cref="ConnectionState.WaitingToReconnect"/>: real time left before that retry.</summary>
        public double SecondsUntilRetry => Math.Max(0, _retryAt - Time.realtimeSinceStartupAsDouble);

        private double _retryAt;

        /// <summary>
        /// While disconnected, why the server ended things for good. It is set before
        /// <see cref="StateChanged"/> is raised.
        /// </summary>
        public DisconnectCause DisconnectCause { get; private set; }

        /// <summary>
        /// True while disconnected because the retries ran out. False for a deliberate disconnect, and
        /// when the server ended things for good. It is set before <see cref="StateChanged"/> is raised.
        /// </summary>
        public bool GaveUp { get; private set; }

        /// <summary>The latest round trip time, or null until one is measured on this connection.</summary>
        public int? LatencyMs { get; private set; }

        /// <summary>Handlers for received messages. Pong is handled internally.</summary>
        public MessageRouter Messages { get; } = new MessageRouter(problem => Debug.LogWarning("[Net] " + problem));

        public event Action<ConnectionState> StateChanged;

        public event Action<int> LatencyChanged;

        private void Awake()
        {
            // The connection acts on the login replies itself, so needing no other handler is fine.
            Messages.On(MessageTypes.AuthOk, _ => { });
            Messages.On(MessageTypes.AuthFailed, _ => { });
        }

        /// <summary>Connects and logs in with the session token. Use it once there is a token.</summary>
        public void Connect(string address, string token)
        {
            // Created first, so that a bad address or token leaves the current connection alone.
            var connection = new ServerConnection(new Uri(address), new ConnectionSettings(), token);
            Disconnect();

            _address = address;
            _token = token;
            StartConnection(connection);
        }

        /// <summary>
        /// Starts over with the last address and token, for example after the retries ran out, or to skip
        /// the wait before the next retry. Unlike <see cref="Connect"/>, it does not pass through
        /// <see cref="ConnectionState.Disconnected"/>, so a match in progress is kept.
        /// It does nothing before the first connection or after <see cref="Disconnect"/>.
        /// In the editor it is also in this component's context menu, in Play mode.
        /// </summary>
        [ContextMenu("Reconnect")]
        public void Reconnect()
        {
            if (_token == null) return;

            var connection = new ServerConnection(new Uri(_address), new ConnectionSettings(), _token);
            // Its remaining events are dropped with it. The close finishes in the background.
            _connection?.StopAsync();
            StartConnection(connection);
            SetState(ConnectionState.Connecting);
        }

        private void StartConnection(ServerConnection connection)
        {
            DisconnectCause = DisconnectCause.Other;
            GaveUp = false;
            _connection = connection;
            _connection.KeepReconnecting = _keepReconnecting;
            _connection.Start();
        }

        /// <summary>Disconnects and forgets the token, for example on logout.</summary>
        public void Disconnect()
        {
            _token = null;
            DisconnectCause = DisconnectCause.Other;
            GaveUp = false;
            if (_connection == null) return;

            // Its remaining events are dropped with it. The close finishes in the background.
            _connection.StopAsync();
            _connection = null;
            SetState(ConnectionState.Disconnected);
        }

        /// <summary>
        /// Sends a request. Returns its id, which the reply copies,
        /// or null when there is no connection and nothing was sent.
        /// </summary>
        public string Send(string type, object payload = null)
        {
            if (_connection == null || State != ConnectionState.Connected) return null;

            string id = "r" + (++_lastRequestId).ToString(CultureInfo.InvariantCulture);
            return _connection.Send(ProtocolCodec.Encode(type, id, payload)) ? id : null;
        }

        private void Update()
        {
            ServerConnection current = _connection;

            // A handler may disconnect or reconnect, which ends the loop.
            while (current != null && current == _connection && current.Events.TryDequeue(out NetworkEvent next))
            {
                Process(next);
            }
        }

        private void OnApplicationQuit()
        {
            // A short wait lets the close reach the server. The work runs off the main thread,
            // so waiting here cannot deadlock.
            _connection?.StopAsync().Wait(TimeSpan.FromSeconds(1));
        }

        private void OnDestroy() => Disconnect();

        private void Process(NetworkEvent next)
        {
            switch (next.Kind)
            {
                case NetworkEventKind.StateChanged:
                    LogState(next);
                    if (next.State == ConnectionState.Disconnected)
                    {
                        DisconnectCause = next.Cause;
                        GaveUp = next.Cause == DisconnectCause.Other;
                    }
                    if (next.State == ConnectionState.WaitingToReconnect)
                    {
                        Retry = next.Retry;
                        _retryAt = Time.realtimeSinceStartupAsDouble + next.RetryDelay.TotalSeconds;
                    }
                    SetState(next.State);
                    break;

                case NetworkEventKind.MessageReceived:
                    Messages.Dispatch(next.Message);
                    break;

                case NetworkEventKind.LatencyMeasured:
                    // Only the first one is logged, to keep the Console readable.
                    if (LatencyMs == null) Debug.Log($"[Net] Latency: {next.LatencyMs} ms.");
                    LatencyMs = next.LatencyMs;
                    LatencyChanged?.Invoke(next.LatencyMs);
                    break;

                case NetworkEventKind.Problem:
                    Debug.LogWarning("[Net] " + next.Detail);
                    break;
            }
        }

        private void LogState(NetworkEvent change)
        {
            string detail = change.Detail == null ? "" : " " + change.Detail;
            string line = $"[Net] {change.State} ({_address}).{detail}";

            // A disconnect that nobody asked for comes with an explanation, such as giving up.
            if (change.State == ConnectionState.Disconnected && change.Detail != null) Debug.LogWarning(line);
            else Debug.Log(line);
        }

        private void SetState(ConnectionState state)
        {
            if (State == state) return;

            State = state;
            if (state != ConnectionState.Connected) LatencyMs = null;
            StateChanged?.Invoke(state);
        }
    }
}
