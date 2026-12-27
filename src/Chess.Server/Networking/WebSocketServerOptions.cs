namespace Chess.Server.Networking;

/// <summary>The "WebSocket" section of the configuration.</summary>
public sealed class WebSocketServerOptions
{
    public const string SectionName = "WebSocket";

    /// <summary>A connection that sends no complete message for this long is dropped.</summary>
    public TimeSpan HeartbeatTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>A connection that has not authenticated after this long is closed, even if it pings.</summary>
    public TimeSpan AuthenticationTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Largest message accepted from a client, in bytes.</summary>
    public int MaxMessageBytes { get; set; } = 8 * 1024;

    /// <summary>Messages that may wait to be sent. A client that falls further behind is dropped.</summary>
    public int SendQueueCapacity { get; set; } = 256;

    /// <summary>Longest time one send may take.</summary>
    public TimeSpan SendTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>How long to wait for the client to finish a close that the server started.</summary>
    public TimeSpan CloseTimeout { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Messages a client can send at once after a quiet period. A client that sends more is closed.</summary>
    public int MessageBurst { get; set; } = 40;

    /// <summary>Messages per second a client can keep sending.</summary>
    public double MessagesPerSecond { get; set; } = 10;

    /// <summary>Open connections, logged in or not. Further ones are refused with HTTP 503.</summary>
    public int MaxConnections { get; set; } = 1000;

    /// <summary>
    /// Open connections from one address, logged in or not. Further ones are refused with HTTP 429.
    /// People who share a home or school network usually share the address.
    /// </summary>
    public int MaxConnectionsPerAddress { get; set; } = 20;

    public bool IsValid() =>
        HeartbeatTimeout > TimeSpan.Zero
        && AuthenticationTimeout > TimeSpan.Zero
        && MaxMessageBytes > 0
        && SendQueueCapacity > 0
        && SendTimeout > TimeSpan.Zero
        && CloseTimeout > TimeSpan.Zero
        && MessageBurst > 0
        && MessagesPerSecond > 0
        && double.IsFinite(MessagesPerSecond)
        && MaxConnections > 0
        && MaxConnectionsPerAddress > 0;
}
