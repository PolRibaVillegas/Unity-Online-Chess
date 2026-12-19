using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Networking;
using ChessClient.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using ConnectionState = ChessClient.Net.ConnectionState;

namespace Chess.Server.Tests;

/// <summary>
/// The Unity client's connection code against the real server. It runs on .NET here,
/// so it does not show how Unity's own WebSocket client behaves.
/// </summary>
public class ClientConnectionTests
{
    [Fact]
    public async Task Connects_AndMeasuresLatencyRepeatedly()
    {
        await using var server = await RunningServer.StartAsync();
        await using var client = new TestConnection(
            server.SocketAddress, new ConnectionSettings { PingInterval = TimeSpan.FromMilliseconds(100) },
            await server.CreateSessionAsync());

        await client.WaitForStateAsync(ConnectionState.Connected);

        for (int i = 0; i < 3; i++)
        {
            NetworkEvent latency = await client.WaitForAsync(e => e.Kind == NetworkEventKind.LatencyMeasured);
            Assert.InRange(latency.LatencyMs, 0, 5000);
        }
    }

    [Fact]
    public async Task SentMessage_GetsItsReply()
    {
        await using var server = await RunningServer.StartAsync();
        await using var client = new TestConnection(
            server.SocketAddress, new ConnectionSettings(), await server.CreateSessionAsync());
        await client.WaitForStateAsync(ConnectionState.Connected);

        Assert.True(client.Connection.Send(
            ProtocolCodec.Encode(MessageTypes.Echo, "r1", new EchoPayload { Text = "hello" })));

        // "auth_ok" is also passed on, so the wait is for the reply itself.
        NetworkEvent reply = await client.WaitForAsync(e =>
            e.Kind == NetworkEventKind.MessageReceived && e.Message.Type == MessageTypes.EchoReply);
        Assert.Equal("r1", reply.Message.Id);
    }

    [Fact]
    public async Task Stop_ClosesProperlyAndEndsDisconnected()
    {
        await using var server = await RunningServer.StartAsync();
        await using var client = new TestConnection(
            server.SocketAddress, new ConnectionSettings(), await server.CreateSessionAsync());
        await client.WaitForAsync(e => e.Kind == NetworkEventKind.LatencyMeasured);

        await client.Connection.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));

        await client.WaitForStateAsync(ConnectionState.Disconnected);
        Assert.Equal(DisconnectReason.ClosedByClient, await server.NextDisconnectAsync());
        Assert.False(client.Connection.Send("{}"));
    }

    [Fact]
    public async Task ServerShutdown_MakesTheClientWaitToReconnect()
    {
        await using var server = await RunningServer.StartAsync();
        await using var client = new TestConnection(
            server.SocketAddress, new ConnectionSettings(), await server.CreateSessionAsync());
        await client.WaitForAsync(e => e.Kind == NetworkEventKind.LatencyMeasured);

        await server.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));

        NetworkEvent waiting = await client.WaitForStateAsync(ConnectionState.WaitingToReconnect);
        Assert.Contains("shutting down", waiting.Detail);
        Assert.Equal(DisconnectReason.ServerShutdown, await server.NextDisconnectAsync());
    }

    [Fact]
    public async Task DroppedClient_Reconnects()
    {
        // The client pings once and then stays quiet too long for this server.
        await using var server = await RunningServer.StartAsync(heartbeatTimeout: "00:00:01");
        await using var client = new TestConnection(server.SocketAddress, new ConnectionSettings
        {
            PingInterval = TimeSpan.FromSeconds(30),
            ReceiveTimeout = TimeSpan.FromSeconds(30),
            FirstReconnectDelay = TimeSpan.FromMilliseconds(100)
        }, await server.CreateSessionAsync());

        await client.WaitForStateAsync(ConnectionState.Connected);
        await client.WaitForStateAsync(ConnectionState.WaitingToReconnect);
        await client.WaitForStateAsync(ConnectionState.Connected);

        Assert.Equal(DisconnectReason.HeartbeatTimeout, await server.NextDisconnectAsync());
    }

    [Fact]
    public async Task SilentServer_IsGivenUpAfterTheReceiveTimeout()
    {
        // Only the first ping is answered, so after it the server says nothing.
        await using var server = await RunningServer.StartAsync();
        await using var client = new TestConnection(server.SocketAddress, new ConnectionSettings
        {
            PingInterval = TimeSpan.FromSeconds(30),
            ReceiveTimeout = TimeSpan.FromSeconds(1)
        }, await server.CreateSessionAsync());

        await client.WaitForStateAsync(ConnectionState.Connected);
        NetworkEvent waiting = await client.WaitForStateAsync(ConnectionState.WaitingToReconnect);

        Assert.Contains("stopped replying", waiting.Detail);
    }

    [Fact]
    public async Task NoServer_KeepsRetrying()
    {
        await using var client = new TestConnection(UnusedAddress(), new ConnectionSettings
        {
            ConnectTimeout = TimeSpan.FromSeconds(1),
            FirstReconnectDelay = TimeSpan.FromMilliseconds(100)
        });

        for (int attempt = 0; attempt < 3; attempt++)
        {
            await client.WaitForStateAsync(ConnectionState.Connecting);
            await client.WaitForStateAsync(ConnectionState.WaitingToReconnect);
        }

        Assert.False(client.Connection.Send("{}"));
    }

    [Fact]
    public async Task NoServer_GivesUpAfterTheRetryLimit()
    {
        await using var client = new TestConnection(UnusedAddress(), new ConnectionSettings
        {
            ConnectTimeout = TimeSpan.FromSeconds(1),
            FirstReconnectDelay = TimeSpan.FromMilliseconds(100),
            MaxReconnectAttempts = 2
        });
        int waits = 0;

        NetworkEvent end = await client.WaitForAsync(e =>
        {
            if (e.State == ConnectionState.WaitingToReconnect) waits++;
            return e.Kind == NetworkEventKind.StateChanged && e.State == ConnectionState.Disconnected;
        });

        Assert.Equal(2, waits);
        Assert.Contains("Gave up after 2 retries", end.Detail);
    }

    [Fact]
    public async Task SuccessfulConnection_StartsTheRetryCountOver()
    {
        // The server drops this quiet client again and again.
        await using var server = await RunningServer.StartAsync(heartbeatTimeout: "00:00:01");
        await using var client = new TestConnection(server.SocketAddress, new ConnectionSettings
        {
            PingInterval = TimeSpan.FromSeconds(30),
            ReceiveTimeout = TimeSpan.FromSeconds(30),
            FirstReconnectDelay = TimeSpan.FromMilliseconds(100),
            MaxReconnectAttempts = 1
        }, await server.CreateSessionAsync());

        // With a single retry, a third connection is only possible if the count started over.
        for (int connection = 0; connection < 3; connection++)
        {
            await client.WaitForStateAsync(ConnectionState.Connected);
        }
    }

    [Fact]
    public async Task Stop_EndsTheWaitBetweenAttempts()
    {
        await using var client = new TestConnection(UnusedAddress(), new ConnectionSettings
        {
            ConnectTimeout = TimeSpan.FromSeconds(1),
            FirstReconnectDelay = TimeSpan.FromSeconds(30),
            MaxReconnectDelay = TimeSpan.FromSeconds(30)
        });
        await client.WaitForStateAsync(ConnectionState.WaitingToReconnect);

        await client.Connection.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));

        await client.WaitForStateAsync(ConnectionState.Disconnected);
    }

    [Fact]
    public async Task RejectedToken_EndsWithoutRetrying()
    {
        await using var server = await RunningServer.StartAsync();
        await using var client = new TestConnection(server.SocketAddress, new ConnectionSettings(), "unknown");
        var states = new List<ConnectionState>();
        var messages = new List<string>();

        NetworkEvent end = await client.WaitForAsync(e =>
        {
            if (e.Kind == NetworkEventKind.MessageReceived) messages.Add(e.Message.Type);
            if (e.Kind == NetworkEventKind.StateChanged) states.Add(e.State);
            return e.Kind == NetworkEventKind.StateChanged && e.State == ConnectionState.Disconnected;
        });

        Assert.Equal(DisconnectCause.LoginRejected, end.Cause);
        Assert.Equal(new[] { ConnectionState.Connecting, ConnectionState.Disconnected }, states);
        Assert.Contains(MessageTypes.AuthFailed, messages);
    }

    [Theory]
    [InlineData(ProtocolInfo.Version + 1, DisconnectCause.ClientOutdated)]
    [InlineData(ProtocolInfo.Version - 1, DisconnectCause.ServerOutdated)]
    // Without the message, the close code alone is enough to stop.
    [InlineData(null, DisconnectCause.ClientOutdated)]
    public async Task RefusedVersion_EndsWithoutRetrying_AlsoDuringAMatch(int? serverVersion, DisconnectCause expected)
    {
        await using WebApplication server = await StartOtherVersionServerAsync(serverVersion);
        var address = new Uri(server.Urls.Single().Replace("http://", "ws://") + "/ws");
        await using var client = new TestConnection(address, new ConnectionSettings());
        client.Connection.KeepReconnecting = true;
        var states = new List<ConnectionState>();

        NetworkEvent end = await client.WaitForAsync(e =>
        {
            if (e.Kind == NetworkEventKind.StateChanged) states.Add(e.State);
            return e.Kind == NetworkEventKind.StateChanged && e.State == ConnectionState.Disconnected;
        });

        Assert.Equal(expected, end.Cause);
        Assert.Equal(new[] { ConnectionState.Connecting, ConnectionState.Disconnected }, states);
    }

    [Fact]
    public async Task ReplacedClient_DoesNotReconnect()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync();
        await using var older = new TestConnection(server.SocketAddress, new ConnectionSettings(), token);
        await older.WaitForStateAsync(ConnectionState.Connected);

        await using var newer = new TestConnection(server.SocketAddress, new ConnectionSettings(), token);
        await newer.WaitForStateAsync(ConnectionState.Connected);

        NetworkEvent end = await older.WaitForStateAsync(ConnectionState.Disconnected);
        Assert.Equal(DisconnectCause.Replaced, end.Cause);
        Assert.False(older.Connection.Send("{}"));
        Assert.Equal(DisconnectReason.Replaced, await server.NextDisconnectAsync());
        Assert.Equal(1, server.Connections.Count);
    }

    [Fact]
    public async Task LoggedOutClient_DoesNotReconnect()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync();
        await using var client = new TestConnection(server.SocketAddress, new ConnectionSettings(), token);
        await client.WaitForStateAsync(ConnectionState.Connected);

        await server.LogOutAsync(token);

        NetworkEvent end = await client.WaitForStateAsync(ConnectionState.Disconnected);
        Assert.Equal(DisconnectCause.SessionEnded, end.Cause);
    }

    [Fact]
    public async Task LoginThatTheServerCannotCheck_IsRetriedUpToTheLimit()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync();
        await server.BreakSessionStorageAsync();
        await using var client = new TestConnection(server.SocketAddress, new ConnectionSettings
        {
            FirstReconnectDelay = TimeSpan.FromMilliseconds(100),
            MaxReconnectAttempts = 2
        }, token);
        int waits = 0;
        bool connected = false;

        // The sockets open, but without an accepted login the retry count must keep growing.
        NetworkEvent end = await client.WaitForAsync(e =>
        {
            if (e.Kind != NetworkEventKind.StateChanged) return false;
            if (e.State == ConnectionState.WaitingToReconnect) waits++;
            if (e.State == ConnectionState.Connected) connected = true;
            return e.State == ConnectionState.Disconnected;
        });

        Assert.False(connected);
        Assert.Equal(2, waits);
        Assert.Equal(DisconnectCause.Other, end.Cause);
        Assert.Contains("Gave up after 2 retries", end.Detail);
    }

    // Refuses every client as a server of that version would. With null, it only closes.
    private static async Task<WebApplication> StartOtherVersionServerAsync(int? version)
    {
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        WebApplication app = builder.Build();
        app.Urls.Add("http://127.0.0.1:0");
        app.UseWebSockets();
        app.Map("/ws", async (HttpContext context) =>
        {
            using WebSocket socket = await context.WebSockets.AcceptWebSocketAsync();
            using var timeout = TestClient.Timeout();
            var buffer = new byte[4096];
            await socket.ReceiveAsync(buffer, timeout.Token);
            if (version != null)
            {
                string refusal = ProtocolCodec.Encode(MessageTypes.Error, "a1", new ErrorPayload
                {
                    Code = ErrorCodes.VersionMismatch, Message = "Another version.", ServerVersion = version
                });
                await socket.SendAsync(
                    Encoding.UTF8.GetBytes(refusal), WebSocketMessageType.Text, true, timeout.Token);
            }

            await socket.CloseAsync(
                (WebSocketCloseStatus)SocketCloseCodes.VersionMismatch, "", timeout.Token);
        });
        await app.StartAsync();
        return app;
    }

    // A port that was free a moment ago, so nothing should be listening on it.
    private static Uri UnusedAddress()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return new Uri($"ws://127.0.0.1:{port}/ws");
    }

    private sealed class TestConnection : IAsyncDisposable
    {
        // The default token is for tests that never reach a server.
        public TestConnection(Uri address, ConnectionSettings settings, string token = "unused")
        {
            Connection = new ServerConnection(address, settings, token);
            Connection.Start();
        }

        public ServerConnection Connection { get; }

        public Task<NetworkEvent> WaitForStateAsync(ConnectionState state) =>
            WaitForAsync(e => e.Kind == NetworkEventKind.StateChanged && e.State == state);

        /// <summary>Takes events in order until one matches.</summary>
        public async Task<NetworkEvent> WaitForAsync(Func<NetworkEvent, bool> matches)
        {
            using var timeout = TestClient.Timeout();
            while (true)
            {
                while (Connection.Events.TryDequeue(out NetworkEvent? next))
                {
                    if (matches(next)) return next;
                }

                await Task.Delay(10, timeout.Token);
            }
        }

        public async ValueTask DisposeAsync() =>
            await Connection.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
    }
}
