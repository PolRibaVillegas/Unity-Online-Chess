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

    /// <summary>The server is stopping.</summary>
    ServerShutdown
}
