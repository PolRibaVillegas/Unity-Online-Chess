// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;
using Chess.Protocol;

namespace ChessClient.Net
{
    public enum NetworkEventKind
    {
        StateChanged,
        MessageReceived,
        LatencyMeasured,
        /// <summary>Something unexpected that did not end the connection.</summary>
        Problem
    }

    /// <summary>Something the background connection reports to the thread that uses it.</summary>
    public sealed class NetworkEvent
    {
        private NetworkEvent(NetworkEventKind kind)
        {
            Kind = kind;
        }

        public NetworkEventKind Kind { get; }

        /// <summary>Set for <see cref="NetworkEventKind.StateChanged"/>.</summary>
        public ConnectionState State { get; private set; }

        /// <summary>Why the state changed, or what the problem was. May be null.</summary>
        public string Detail { get; private set; }

        /// <summary>Set when <see cref="State"/> is <see cref="ConnectionState.Disconnected"/>.</summary>
        public DisconnectCause Cause { get; private set; }

        /// <summary>With <see cref="ConnectionState.WaitingToReconnect"/>: the number of the coming retry.</summary>
        public int Retry { get; private set; }

        /// <summary>With <see cref="ConnectionState.WaitingToReconnect"/>: the wait before that retry.</summary>
        public TimeSpan RetryDelay { get; private set; }

        /// <summary>Set for <see cref="NetworkEventKind.MessageReceived"/>.</summary>
        public MessageEnvelope Message { get; private set; }

        /// <summary>Round trip time, set for <see cref="NetworkEventKind.LatencyMeasured"/>.</summary>
        public int LatencyMs { get; private set; }

        public static NetworkEvent StateChanged(
            ConnectionState state, string detail = null, DisconnectCause cause = DisconnectCause.Other) =>
            new NetworkEvent(NetworkEventKind.StateChanged) { State = state, Detail = detail, Cause = cause };

        public static NetworkEvent Waiting(string detail, int retry, TimeSpan delay) =>
            new NetworkEvent(NetworkEventKind.StateChanged)
            {
                State = ConnectionState.WaitingToReconnect, Detail = detail, Retry = retry, RetryDelay = delay
            };

        public static NetworkEvent Received(MessageEnvelope message) =>
            new NetworkEvent(NetworkEventKind.MessageReceived) { Message = message };

        public static NetworkEvent Latency(int milliseconds) =>
            new NetworkEvent(NetworkEventKind.LatencyMeasured) { LatencyMs = milliseconds };

        public static NetworkEvent Problem(string detail) =>
            new NetworkEvent(NetworkEventKind.Problem) { Detail = detail };
    }
}
