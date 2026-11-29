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

    public bool IsValid() =>
        HeartbeatTimeout > TimeSpan.Zero
        && AuthenticationTimeout > TimeSpan.Zero
        && MaxMessageBytes > 0
        && SendQueueCapacity > 0
        && SendTimeout > TimeSpan.Zero
        && CloseTimeout > TimeSpan.Zero;
}
