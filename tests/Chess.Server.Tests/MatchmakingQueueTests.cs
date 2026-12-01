using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Networking;

namespace Chess.Server.Tests;

/// <summary>The matchmaking queue, through real sockets. Pairing is not part of it yet.</summary>
public class MatchmakingQueueTests
{
    [Fact]
    public async Task Join_QueuesThePlayerAndRepliesWithTheSameId()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAuthenticatedAsync();

        bool searching = await JoinAsync(client, "j7");

        Assert.True(searching);
        Assert.Equal(1, server.Queue.Count);
    }

    [Fact]
    public async Task JoinTwice_StaysQueuedOnce()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAuthenticatedAsync();

        Assert.True(await JoinAsync(client));
        Assert.True(await JoinAsync(client));

        Assert.Equal(1, server.Queue.Count);
    }

    [Fact]
    public async Task Leave_RemovesThePlayerAndTheyCanJoinAgain()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAuthenticatedAsync();
        await JoinAsync(client);

        Assert.False(await LeaveAsync(client, "l3"));
        Assert.Equal(0, server.Queue.Count);

        Assert.True(await JoinAsync(client));
        Assert.Equal(1, server.Queue.Count);
    }

    [Fact]
    public async Task LeaveWithoutJoining_RepliesNotSearching()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAuthenticatedAsync();

        Assert.False(await LeaveAsync(client));

        Assert.Equal(0, server.Queue.Count);
        await client.AssertAnswersPingAsync();
    }

    [Theory]
    [InlineData(MessageTypes.QueueJoin)]
    [InlineData(MessageTypes.QueueLeave)]
    public async Task BeforeAuthentication_QueueMessagesAreRefused(string type)
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();

        await client.SendTextAsync(ProtocolCodec.Encode(type, "4"));
        MessageEnvelope reply = await client.ReceiveMessageAsync();

        Assert.Equal(MessageTypes.Error, reply.Type);
        Assert.Equal("4", reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out ErrorPayload error));
        Assert.Equal(ErrorCodes.NotAuthenticated, error.Code);
        Assert.Equal(0, server.Queue.Count);
    }

    [Fact]
    public async Task TwoAccounts_BothWait_AndOneDisconnectingLeavesTheOther()
    {
        await using var server = await RunningServer.StartAsync();
        using var first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        using var second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));
        await JoinAsync(first);
        await JoinAsync(second);
        Assert.Equal(2, server.Queue.Count);

        using var timeout = TestClient.Timeout();
        await first.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
        Assert.Equal(DisconnectReason.ClosedByClient, await server.NextDisconnectAsync());

        Assert.Equal(1, server.Queue.Count);
        await second.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task ClosedConnection_LeavesTheQueue_AndAReconnectStartsOutsideIt()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("PolR");
        using (var client = await server.ConnectAuthenticatedAsync(token))
        {
            await JoinAsync(client);
            using var timeout = TestClient.Timeout();
            await client.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
            Assert.Equal(DisconnectReason.ClosedByClient, await server.NextDisconnectAsync());
        }

        Assert.Equal(0, server.Queue.Count);

        using var again = await server.ConnectAuthenticatedAsync(token);
        Assert.Equal(0, server.Queue.Count);
        Assert.True(await JoinAsync(again));
        Assert.Equal(1, server.Queue.Count);
    }

    [Fact]
    public async Task SilentConnection_LeavesTheQueueWhenTheHeartbeatTimesOut()
    {
        await using var server = await RunningServer.StartAsync(heartbeatTimeout: "00:00:02");
        using var client = await server.ConnectAuthenticatedAsync();
        await JoinAsync(client);
        Assert.Equal(1, server.Queue.Count);

        // The client says nothing more.
        Assert.Equal(DisconnectReason.HeartbeatTimeout, await server.NextDisconnectAsync());

        Assert.Equal(0, server.Queue.Count);
    }

    [Fact]
    public async Task ReplacedConnection_LeavesTheQueue_AndTheNewOneIsNotQueued()
    {
        await using var server = await RunningServer.StartAsync();
        using var older = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("PolR"));
        await JoinAsync(older);
        Assert.Equal(1, server.Queue.Count);

        using var newer = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("PolR"));

        Assert.Equal(Code(SocketCloseCodes.Replaced), await older.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.Replaced, await server.NextDisconnectAsync());
        Assert.Equal(0, server.Queue.Count);

        // The newer connection was not removed by the older one ending, and it can queue.
        Assert.True(await JoinAsync(newer));
        Assert.Equal(1, server.Queue.Count);
    }

    [Fact]
    public async Task LoggedOutSession_LeavesTheQueue()
    {
        await using var server = await RunningServer.StartAsync();
        string token = await server.CreateSessionAsync("PolR");
        using var client = await server.ConnectAuthenticatedAsync(token);
        await JoinAsync(client);
        Assert.Equal(1, server.Queue.Count);

        await server.LogOutAsync(token);

        Assert.Equal(Code(SocketCloseCodes.SessionEnded), await client.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.SessionEnded, await server.NextDisconnectAsync());
        Assert.Equal(0, server.Queue.Count);
    }

    private static Task<bool> JoinAsync(ClientWebSocket client, string id = "j1") =>
        RequestAsync(client, MessageTypes.QueueJoin, id);

    private static Task<bool> LeaveAsync(ClientWebSocket client, string id = "l1") =>
        RequestAsync(client, MessageTypes.QueueLeave, id);

    /// <summary>Sends the request and returns "searching" from the reply, after checking the reply's shape.</summary>
    private static async Task<bool> RequestAsync(ClientWebSocket client, string type, string id)
    {
        await client.SendTextAsync(ProtocolCodec.Encode(type, id));
        MessageEnvelope reply = await client.ReceiveMessageAsync();

        Assert.Equal(MessageTypes.QueueStatus, reply.Type);
        Assert.Equal(id, reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out QueueStatusPayload status));
        return status.Searching;
    }

    private static WebSocketCloseStatus Code(int code) => (WebSocketCloseStatus)code;
}
