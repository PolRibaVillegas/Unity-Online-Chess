using System.Net;
using System.Net.Sockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Networking;
using ChessClient.Net;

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
            server.SocketAddress, new ConnectionSettings { PingInterval = TimeSpan.FromMilliseconds(100) });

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
        await using var client = new TestConnection(server.SocketAddress, new ConnectionSettings());
        await client.WaitForStateAsync(ConnectionState.Connected);

        Assert.True(client.Connection.Send(
            ProtocolCodec.Encode(MessageTypes.Echo, "r1", new EchoPayload { Text = "hello" })));

        NetworkEvent reply = await client.WaitForAsync(e => e.Kind == NetworkEventKind.MessageReceived);
        Assert.Equal(MessageTypes.EchoReply, reply.Message.Type);
        Assert.Equal("r1", reply.Message.Id);
    }

    [Fact]
    public async Task Stop_ClosesProperlyAndEndsDisconnected()
    {
        await using var server = await RunningServer.StartAsync();
        await using var client = new TestConnection(server.SocketAddress, new ConnectionSettings());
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
        await using var client = new TestConnection(server.SocketAddress, new ConnectionSettings());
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
        });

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
        });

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
        });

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
        public TestConnection(Uri address, ConnectionSettings settings)
        {
            Connection = new ServerConnection(address, settings);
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
