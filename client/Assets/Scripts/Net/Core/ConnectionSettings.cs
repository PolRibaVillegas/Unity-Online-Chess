// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

using System;

namespace ChessClient.Net
{
    /// <summary>Timings and limits of the client connection. See docs/protocol.md.</summary>
    public sealed class ConnectionSettings
    {
        public TimeSpan PingInterval { get; set; } = TimeSpan.FromSeconds(5);

        /// <summary>The server counts as lost when nothing arrives for this long.</summary>
        public TimeSpan ReceiveTimeout { get; set; } = TimeSpan.FromSeconds(15);

        public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(5);

        public TimeSpan SendTimeout { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>How long a deliberate disconnect waits for each part of the close.</summary>
        public TimeSpan CloseTimeout { get; set; } = TimeSpan.FromSeconds(1);

        public TimeSpan FirstReconnectDelay { get; set; } = TimeSpan.FromSeconds(1);

        public TimeSpan MaxReconnectDelay { get; set; } = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Retries in a row before giving up. The count starts over after a connection whose
        /// login the server accepted. With the default delays, ten retries wait about three minutes.
        /// </summary>
        public int MaxReconnectAttempts { get; set; } = 10;

        /// <summary>
        /// The wait between attempts while <see cref="ServerConnection.KeepReconnecting"/> is on, varied by
        /// up to 20%. There is no limit on the attempts then.
        /// </summary>
        public TimeSpan MatchReconnectDelay { get; set; } = TimeSpan.FromSeconds(2);

        /// <summary>Largest message accepted from the server, in bytes.</summary>
        public int MaxMessageBytes { get; set; } = 256 * 1024;
    }
}
