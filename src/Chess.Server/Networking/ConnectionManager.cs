using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using Chess.Server.Matchmaking;
using Microsoft.Extensions.Options;

namespace Chess.Server.Networking;

/// <summary>Accepts WebSocket requests and keeps track of the open connections.</summary>
public sealed class ConnectionManager
{
    private readonly ConcurrentDictionary<string, ClientConnection> _connections = new();
    private readonly MessageDispatcher _dispatcher;
    private readonly AccountConnections _accounts;
    private readonly Matchmaker _matchmaker;
    private readonly IOptions<WebSocketServerOptions> _options;
    private readonly ILogger<ConnectionManager> _logger;
    private volatile bool _stopping;
    private long _lastId;

    // Counted from the moment a request arrives, so many at once cannot pass the limit together.
    private int _open;
    private int _reportedFull;

    // How many connections each address has open, and whether a refusal was logged since its first one.
    private readonly object _addressLock = new();
    private readonly Dictionary<string, (int Open, bool Reported)> _byAddress = new();

    public ConnectionManager(
        MessageDispatcher dispatcher,
        AccountConnections accounts,
        Matchmaker matchmaker,
        IOptions<WebSocketServerOptions> options,
        ILogger<ConnectionManager> logger)
    {
        _dispatcher = dispatcher;
        _accounts = accounts;
        _matchmaker = matchmaker;
        _options = options;
        _logger = logger;
    }

    /// <summary>Number of open connections.</summary>
    public int Count => _connections.Count;

    /// <summary>Raised once for each connection after it has ended and been removed.</summary>
    public event Action<string, DisconnectReason>? Disconnected;

    public async Task HandleAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync("This endpoint accepts WebSocket connections only.");
            return;
        }

        int limit = _options.Value.MaxConnections;
        try
        {
            if (Interlocked.Increment(ref _open) > limit)
            {
                // Once each time it fills up, so that refused clients cannot fill the log.
                if (Interlocked.Exchange(ref _reportedFull, 1) == 0)
                {
                    _logger.LogWarning("The limit of {Limit} connections is reached. New ones are refused.", limit);
                }

                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsync("The server is full.");
                return;
            }

            Volatile.Write(ref _reportedFull, 0);

            string address = ClientAddress.LimitKey(context.Connection.RemoteIpAddress);
            if (!TryEnter(address))
            {
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await context.Response.WriteAsync("Too many connections from this address.");
                return;
            }

            try
            {
                await ServeAsync(context);
            }
            finally
            {
                Leave(address);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _open);
        }
    }

    private bool TryEnter(string address)
    {
        int limit = _options.Value.MaxConnectionsPerAddress;
        lock (_addressLock)
        {
            (int open, bool reported) = _byAddress.GetValueOrDefault(address);
            if (open < limit)
            {
                _byAddress[address] = (open + 1, reported);
                return true;
            }

            _byAddress[address] = (open, true);
            if (reported) return false;
        }

        // Once until all its connections have ended, so that refused clients cannot fill the log.
        _logger.LogWarning(
            "The address {Address} has {Limit} open connections. Its new ones are refused.", address, limit);
        return false;
    }

    private void Leave(string address)
    {
        lock (_addressLock)
        {
            (int open, bool reported) = _byAddress[address];
            if (open > 1) _byAddress[address] = (open - 1, reported);
            else _byAddress.Remove(address);
        }
    }

    private async Task ServeAsync(HttpContext context)
    {
        using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();

        // A counter: short in the logs, and unique while the server runs.
        string id = Interlocked.Increment(ref _lastId).ToString(CultureInfo.InvariantCulture);
        using IDisposable? scope = _logger.BeginScope("Connection {ConnectionId}", id);

        var connection = new ClientConnection(id, socket, _options, _logger);
        _connections[id] = connection;

        // Leaves the queue and any match the moment a close starts, so nobody is paired with a closing connection.
        connection.Closing += c => _matchmaker.ConnectionEnded(c);

        _logger.LogInformation(
            "Client {ConnectionId} connected from {RemoteAddress}. Open connections: {Count}",
            id, ClientAddress.Text(context.Connection.RemoteIpAddress), Count);

        // A request accepted while the server was starting to stop would be missed by CloseAll.
        if (_stopping) CloseForShutdown(connection);

        DisconnectReason reason = DisconnectReason.ConnectionLost;
        try
        {
            reason = await connection.RunAsync(_dispatcher.HandleAsync, context.RequestAborted);
        }
        finally
        {
            // Also when the connection ended without a close of ours, for example a lost connection.
            _matchmaker.ConnectionEnded(connection);
            _accounts.Remove(connection);
            _connections.TryRemove(id, out _);
            if (connection.RejectedMessages > 0)
            {
                _logger.LogWarning(
                    "Client {Client} had {Count} rejected messages in total.",
                    connection.LogName, connection.RejectedMessages);
            }

            _logger.LogInformation(
                "Client {Client} disconnected: {Reason}. Open connections: {Count}",
                connection.LogName, reason, Count);
            Disconnected?.Invoke(id, reason);
        }
    }

    public void CloseAll()
    {
        _stopping = true;
        foreach (ClientConnection connection in _connections.Values)
        {
            CloseForShutdown(connection);
        }
    }

    private static void CloseForShutdown(ClientConnection connection) =>
        connection.Close(DisconnectReason.ServerShutdown,
            WebSocketCloseStatus.EndpointUnavailable, "The server is shutting down.");
}
