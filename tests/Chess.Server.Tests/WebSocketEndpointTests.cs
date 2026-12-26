using System.Diagnostics;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Networking;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Chess.Server.Tests;

public class WebSocketEndpointTests
{
    [Fact]
    public async Task Ping_GetsAPongWithTheSameId()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();

        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping, "41"));
        MessageEnvelope reply = await client.ReceiveMessageAsync();

        Assert.Equal(MessageTypes.Pong, reply.Type);
        Assert.Equal("41", reply.Id);
    }

    [Fact]
    public async Task Replies_ArriveInOrderWithTheIdUnchanged()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAuthenticatedAsync();

        for (int i = 0; i < 30; i++)
        {
            await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping, "ñ ♞ " + i));
        }

        for (int i = 0; i < 30; i++)
        {
            MessageEnvelope reply = await client.ReceiveMessageAsync();

            Assert.Equal(MessageTypes.Pong, reply.Type);
            Assert.Equal("ñ ♞ " + i, reply.Id);
        }
    }

    [Theory]
    [InlineData("hello", ErrorCodes.InvalidMessage, null)]
    [InlineData("""{"type":"dance","id":"4"}""", ErrorCodes.UnknownType, "4")]
    [InlineData("""{"type":"request_state","id":"5","payload":{}}""", ErrorCodes.InvalidPayload, "5")]
    public async Task BadMessage_GetsAnErrorAndTheConnectionStaysOpen(string text, string code, string? id)
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAuthenticatedAsync();

        await client.SendTextAsync(text);
        MessageEnvelope reply = await client.ReceiveMessageAsync();

        Assert.Equal(MessageTypes.Error, reply.Type);
        Assert.Equal(id, reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out ErrorPayload error));
        Assert.Equal(code, error.Code);

        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping, "next"));
        Assert.Equal(MessageTypes.Pong, (await client.ReceiveMessageAsync()).Type);
    }

    [Fact]
    public async Task FragmentedMessage_IsPutBackTogether()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();
        byte[] bytes = Encoding.UTF8.GetBytes(ProtocolCodec.Encode(MessageTypes.Ping, "split"));

        await client.SendBytesAsync(bytes[..5], WebSocketMessageType.Text, endOfMessage: false);
        await client.SendBytesAsync(bytes[5..], WebSocketMessageType.Text);

        Assert.Equal("split", (await client.ReceiveMessageAsync()).Id);
    }

    [Fact]
    public async Task BinaryMessage_ClosesTheConnection()
    {
        await AssertRejectedAsync(
            new byte[] { 1, 2, 3 }, WebSocketMessageType.Binary, WebSocketCloseStatus.InvalidMessageType);
    }

    [Fact]
    public async Task OversizedMessage_ClosesTheConnection()
    {
        await AssertRejectedAsync(
            Encoding.UTF8.GetBytes(new string('a', 9000)),
            WebSocketMessageType.Text, WebSocketCloseStatus.MessageTooBig);
    }

    [Fact]
    public async Task InvalidUtf8_ClosesTheConnection()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();
        using var timeout = TestClient.Timeout();

        await client.SendBytesAsync(new byte[] { 0xC3, 0x28 }, WebSocketMessageType.Text);

        // .NET itself rejects this and does not wait for an answer to its close, so none is sent.
        WebSocketReceiveResult result =
            await client.ReceiveAsync(new ArraySegment<byte>(new byte[256]), timeout.Token);

        Assert.Equal(WebSocketCloseStatus.InvalidPayloadData, result.CloseStatus);
        Assert.Equal(DisconnectReason.ProtocolViolation, await server.NextDisconnectAsync());
    }

    [Fact]
    public async Task SilentClient_IsDroppedAfterTheHeartbeatTimeout()
    {
        await using var server = await RunningServer.StartAsync(heartbeatTimeout: "00:00:01");
        var watch = Stopwatch.StartNew();

        // The client neither sends nor reads, like one that has vanished.
        using var client = await server.ConnectAsync();

        Assert.Equal(DisconnectReason.HeartbeatTimeout, await server.NextDisconnectAsync());
        // A little under the timeout, to allow for timer precision.
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(900), $"Dropped after {watch.Elapsed}.");
        Assert.Equal(0, server.Connections.Count);
    }

    [Fact]
    public async Task PingingClient_StaysConnectedBeyondTheHeartbeatTimeout()
    {
        await using var server = await RunningServer.StartAsync(heartbeatTimeout: "00:00:02");
        using var client = await server.ConnectAsync();
        var watch = Stopwatch.StartNew();

        while (watch.Elapsed < TimeSpan.FromSeconds(5))
        {
            await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping));
            Assert.Equal(MessageTypes.Pong, (await client.ReceiveMessageAsync()).Type);
            await Task.Delay(300);
        }

        Assert.False(server.HasPendingDisconnect);
        Assert.Equal(1, server.Connections.Count);
    }

    [Fact]
    public async Task UnfinishedFragments_DoNotKeepTheConnectionAlive()
    {
        await using var server = await RunningServer.StartAsync(heartbeatTimeout: "00:00:01");
        using var client = await server.ConnectAsync();
        Task<DisconnectReason> disconnected = server.NextDisconnectAsync();

        try
        {
            for (int i = 0; i < 40 && !disconnected.IsCompleted; i++)
            {
                await client.SendBytesAsync(
                    new byte[] { (byte)' ' }, WebSocketMessageType.Text, endOfMessage: false);
                await Task.Delay(200);
            }
        }
        catch (WebSocketException)
        {
            // Expected once the server has dropped the connection.
        }

        Assert.Equal(DisconnectReason.HeartbeatTimeout, await disconnected);
    }

    [Fact]
    public async Task ClientClose_IsReportedAsClosedByClient()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();
        using var timeout = TestClient.Timeout();

        await client.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", timeout.Token);

        Assert.Equal(DisconnectReason.ClosedByClient, await server.NextDisconnectAsync());
        Assert.Equal(0, server.Connections.Count);
    }

    [Fact]
    public async Task AbortedClient_IsReportedAsConnectionLost()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();
        // A reply proves that the server is already serving this connection.
        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping));
        await client.ReceiveMessageAsync();

        client.Abort();

        Assert.Equal(DisconnectReason.ConnectionLost, await server.NextDisconnectAsync());
        Assert.Equal(0, server.Connections.Count);
    }

    [Fact]
    public async Task StoppingTheServer_ClosesConnectionsAndSaysWhy()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();
        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping));
        await client.ReceiveMessageAsync();

        Task stopping = server.StopAsync();

        Assert.Equal(WebSocketCloseStatus.EndpointUnavailable, await client.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.ServerShutdown, await server.NextDisconnectAsync());
        await stopping;
    }

    [Fact]
    public async Task PlainHttpRequest_ToTheSocketEndpointIsRejected()
    {
        await using var server = await RunningServer.StartAsync();
        using var http = new HttpClient { BaseAddress = server.HttpAddress };

        using HttpResponseMessage response = await http.GetAsync("/ws");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("HeartbeatTimeout=00:00:00")]
    [InlineData("MessageBurst=0")]
    [InlineData("MessagesPerSecond=0")]
    [InlineData("MessagesPerSecond=NaN")]
    [InlineData("MaxConnections=0")]
    public async Task InvalidSettings_StopTheServerFromStarting(string setting)
    {
        await using WebApplication app = ServerApp.Create(new[]
        {
            "--urls=http://127.0.0.1:0",
            "--WebSocket:" + setting
        }, RecordingEmailSender.Use);

        await Assert.ThrowsAsync<OptionsValidationException>(() => app.StartAsync());
    }

    private static async Task AssertRejectedAsync(
        byte[] bytes, WebSocketMessageType type, WebSocketCloseStatus expected)
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();

        await client.SendBytesAsync(bytes, type);

        Assert.Equal(expected, await client.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.ProtocolViolation, await server.NextDisconnectAsync());
    }
}
