namespace Chess.Protocol
{
    /// <summary>
    /// This game's own WebSocket close codes. After <see cref="Replaced"/>, <see cref="AuthFailed"/>,
    /// <see cref="SessionEnded"/> or <see cref="VersionMismatch"/> the client must not reconnect on its own.
    /// </summary>
    public static class SocketCloseCodes
    {
        /// <summary>A newer connection logged in to the same account.</summary>
        public const int Replaced = 4001;

        /// <summary>The session token was not accepted.</summary>
        public const int AuthFailed = 4002;

        /// <summary>The connection's session was logged out.</summary>
        public const int SessionEnded = 4003;

        /// <summary>No successful "auth" arrived in time. The client may try again.</summary>
        public const int AuthTimeout = 4004;

        /// <summary>The client uses another protocol version. The session token is still valid.</summary>
        public const int VersionMismatch = 4005;

        /// <summary>The client sent messages faster than the server allows. It may connect again.</summary>
        public const int TooManyMessages = 4006;
    }
}
