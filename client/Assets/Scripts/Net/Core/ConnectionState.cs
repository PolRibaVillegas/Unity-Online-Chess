// Also compiled by tests/Chess.Server.Tests: no Unity APIs here.
#nullable disable

namespace ChessClient.Net
{
    public enum ConnectionState
    {
        Disconnected,
        /// <summary>Opening the socket, or waiting for the server to accept the login.</summary>
        Connecting,
        /// <summary>Open and authenticated.</summary>
        Connected,
        WaitingToReconnect
    }

    /// <summary>Why the server will not be tried again. It comes with <see cref="ConnectionState.Disconnected"/>.</summary>
    public enum DisconnectCause
    {
        /// <summary>Any other end, such as a deliberate disconnect or running out of retries.</summary>
        Other,
        /// <summary>The server did not accept the session token. A new login is needed.</summary>
        LoginRejected,
        /// <summary>A newer connection logged in to the same account. The token is still valid.</summary>
        Replaced,
        /// <summary>The session was logged out.</summary>
        SessionEnded,
        /// <summary>This game's protocol version is older than the server's. The token is still valid.</summary>
        ClientOutdated,
        /// <summary>This game's protocol version is newer than the server's. The token is still valid.</summary>
        ServerOutdated
    }
}
