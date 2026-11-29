using System.Net.WebSockets;
using System.Threading.Channels;
using Chess.Server.Networking;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>The real server on a free local port, so the tests use real sockets.</summary>
internal sealed class RunningServer : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly TestDatabase _database;
    private readonly Channel<DisconnectReason> _disconnects = Channel.CreateUnbounded<DisconnectReason>();

    private RunningServer(WebApplication app, TestDatabase database)
    {
        _app = app;
        _database = database;
        Connections = app.Services.GetRequiredService<ConnectionManager>();
        Connections.Disconnected += (_, reason) => _disconnects.Writer.TryWrite(reason);
    }

    public ConnectionManager Connections { get; }

    public Uri HttpAddress => new(_app.Urls.First());

    public Uri SocketAddress => new UriBuilder(HttpAddress) { Scheme = "ws", Path = "/ws" }.Uri;

    /// <param name="heartbeatTimeout">The default is long, so that it cannot affect unrelated tests.</param>
    public static async Task<RunningServer> StartAsync(string heartbeatTimeout = "00:00:30")
    {
        var database = new TestDatabase();
        WebApplication app = ServerApp.Create(new[]
        {
            database.ServerArgument,
            "--urls=http://127.0.0.1:0",
            "--WebSocket:HeartbeatTimeout=" + heartbeatTimeout,
            "--WebSocket:CloseTimeout=00:00:02",
            "--WebSocket:MaxMessageBytes=8192"
        });
        var server = new RunningServer(app, database);
        await app.StartAsync();
        return server;
    }

    public async Task<ClientWebSocket> ConnectAsync()
    {
        var client = new ClientWebSocket();
        using var timeout = TestClient.Timeout();
        await client.ConnectAsync(SocketAddress, timeout.Token);
        return client;
    }

    /// <summary>Waits until the server has ended a connection, and returns why.</summary>
    public async Task<DisconnectReason> NextDisconnectAsync()
    {
        using var timeout = TestClient.Timeout();
        return await _disconnects.Reader.ReadAsync(timeout.Token);
    }

    public bool HasPendingDisconnect => _disconnects.Reader.TryPeek(out _);

    public Task StopAsync() => _app.StopAsync();

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        _database.Dispose();
    }
}
