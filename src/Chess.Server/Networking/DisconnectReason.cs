namespace Chess.Server.Networking;

/// <summary>Why a connection ended.</summary>
public enum DisconnectReason
{
    /// <summary>The client closed the connection properly.</summary>
    ClosedByClient,

    /// <summary>Nothing arrived within the heartbeat timeout.</summary>
    HeartbeatTimeout,

    /// <summary>The connection broke, or a send failed.</summary>
    ConnectionLost,

    /// <summary>The client sent a binary, oversized or malformed WebSocket message.</summary>
    ProtocolViolation,

    /// <summary>The client did not read its messages fast enough.</summary>
    SendQueueFull,

    /// <summary>The client sent messages faster than the limit.</summary>
    TooManyMessages,

    /// <summary>The server is stopping.</summary>
    ServerShutdown,

    /// <summary>A newer connection logged in to the same account.</summary>
    Replaced,

    /// <summary>The session token was not accepted.</summary>
    AuthenticationFailed,

    /// <summary>The client uses another protocol version.</summary>
    VersionMismatch,

    /// <summary>The client did not authenticate in time.</summary>
    AuthenticationTimeout,

    /// <summary>The connection's session was logged out.</summary>
    SessionEnded,

    /// <summary>The server failed while handling the connection.</summary>
    ServerError
}
