using System.Net;
using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;
using Chess.Server.Networking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Chess.Server.Tests;

/// <summary>What the server does with clients that send too much, or when it fails itself.</summary>
public class ConnectionLimitTests
{
    [Fact]
    public void Allowance_AcceptsABurstAndThenASteadyRate()
    {
        var time = new FakeTime();
        var allowance = new MessageAllowance(time, burst: 3, perSecond: 2);

        Assert.True(allowance.TryTake());
        Assert.True(allowance.TryTake());
        Assert.True(allowance.TryTake());
        Assert.False(allowance.TryTake());

        time.Advance(TimeSpan.FromMilliseconds(400));
        Assert.False(allowance.TryTake());
        time.Advance(TimeSpan.FromMilliseconds(200));
        Assert.True(allowance.TryTake());
        Assert.False(allowance.TryTake());
    }

    [Fact]
    public void Allowance_NeverHoldsMoreThanTheBurst()
    {
        var time = new FakeTime();
        var allowance = new MessageAllowance(time, burst: 2, perSecond: 10);

        time.Advance(TimeSpan.FromHours(1));

        Assert.True(allowance.TryTake());
        Assert.True(allowance.TryTake());
        Assert.False(allowance.TryTake());
    }

    [Fact]
    public async Task Flood_ClosesTheConnection_AndTheClientCanComeBack()
    {
        await using var server = await RunningServer.StartAsync(
            settings: new[] { "WebSocket:MessageBurst=5", "WebSocket:MessagesPerSecond=0.01" });
        string token = await server.CreateSessionAsync();
        using var client = await server.ConnectAuthenticatedAsync(token);

        // The login was the first of the five.
        for (int i = 0; i < 5; i++)
        {
            await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping));
        }

        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(MessageTypes.Pong, (await client.ReceiveMessageAsync()).Type);
        }

        Assert.Equal((WebSocketCloseStatus)SocketCloseCodes.TooManyMessages, await client.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.TooManyMessages, await server.NextDisconnectAsync());
        using var again = await server.ConnectAuthenticatedAsync(token);
        await again.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task ConnectionsOverTheLimit_AreRefusedUntilOneLeaves()
    {
        await using var server = await RunningServer.StartAsync(settings: "WebSocket:MaxConnections=2");
        using var first = await server.ConnectAsync();
        using var second = await server.ConnectAsync();

        // Refused ones do not take a place, so the third try gets the same answer.
        for (int i = 0; i < 3; i++)
        {
            using var refused = new ClientWebSocket();
            refused.Options.CollectHttpResponseDetails = true;
            using var connecting = TestClient.Timeout();
            await Assert.ThrowsAsync<WebSocketException>(
                () => refused.ConnectAsync(server.SocketAddress, connecting.Token));
            Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.HttpStatusCode);
        }

        await second.AssertAnswersPingAsync();

        using var closing = TestClient.Timeout();
        await first.CloseAsync(WebSocketCloseStatus.NormalClosure, "", closing.Token);
        await server.NextDisconnectAsync();

        // The place is free just after the disconnection is reported, so the first try can be too early.
        ClientWebSocket? next = null;
        for (int attempt = 0; next == null; attempt++)
        {
            try
            {
                next = await server.ConnectAsync();
            }
            catch (WebSocketException) when (attempt < 50)
            {
                await Task.Delay(20);
            }
        }

        using (next)
        {
            await next.AssertAnswersPingAsync();
        }
    }

    [Fact]
    public async Task RejectedMessages_AreLoggedAFewTimesAndThenCounted()
    {
        var logs = new RecordingLogs();
        await using var server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<ILoggerProvider>(logs));
        using var client = await server.ConnectAuthenticatedAsync();

        for (int i = 0; i < 20; i++)
        {
            await client.SendTextAsync("nonsense");
            await client.ReceiveMessageAsync();
        }

        using var closing = TestClient.Timeout();
        await client.CloseAsync(WebSocketCloseStatus.NormalClosure, "", closing.Token);
        await server.NextDisconnectAsync();

        IReadOnlyList<string> warnings = logs.At(LogLevel.Warning);
        Assert.Equal(ClientConnection.LoggedRejections, warnings.Count(text => text.Contains(": rejected a message")));
        Assert.Contains(warnings, text => text.Contains("had 20 rejected messages in total"));
    }

    [Fact]
    public async Task EmptyFragmentsWithoutEnd_CloseTheConnection()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();

        for (int i = 0; i < ClientConnection.MaxFragments; i++)
        {
            await client.SendBytesAsync(Array.Empty<byte>(), WebSocketMessageType.Text, endOfMessage: false);
        }

        Assert.Equal((WebSocketCloseStatus)SocketCloseCodes.TooManyMessages, await client.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.TooManyMessages, await server.NextDisconnectAsync());
    }

    [Fact]
    public async Task FragmentsAreCountedPerMessage()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAsync();

        for (int message = 0; message < 3; message++)
        {
            for (int i = 0; i < ClientConnection.MaxFragments - 1; i++)
            {
                await client.SendBytesAsync(Array.Empty<byte>(), WebSocketMessageType.Text, endOfMessage: false);
            }

            await client.AssertAnswersPingAsync();
        }
    }

    [Fact]
    public async Task FailedPairing_ClosesBothPlayers_AndLaterOnesArePaired()
    {
        var logs = new RecordingLogs();
        await using var server = await RunningServer.StartAsync(configureServices: services =>
        {
            services.AddSingleton<IMatchRandom>(new BrokenOnce());
            services.AddSingleton<ILoggerProvider>(logs);
        });
        using var first = await JoinAsync(server, "First");
        using var second = await JoinAsync(server, "Second");

        // Neither may go on waiting for a match that will not come.
        Assert.Equal(WebSocketCloseStatus.InternalServerError, await first.ReceiveCloseAsync());
        Assert.Equal(WebSocketCloseStatus.InternalServerError, await second.ReceiveCloseAsync());
        Assert.Contains("could not be paired", Assert.Single(logs.Failures));
        Assert.Equal(0, server.Matchmaker.ActiveMatchCount);

        using var firstAgain = await JoinAsync(server, "First");
        using var third = await JoinAsync(server, "Third");
        Assert.Equal(MessageTypes.MatchFound, (await firstAgain.ReceiveMessageAsync()).Type);
        Assert.Equal(MessageTypes.MatchFound, (await third.ReceiveMessageAsync()).Type);
    }

    [Fact]
    public async Task ServerFailure_ClosesThatConnection_AndTheMatchGoesOn()
    {
        var logs = new RecordingLogs();
        var time = new FailingTime();
        await using var server = await RunningServer.StartAsync(configureServices: services =>
        {
            services.AddSingleton<TimeProvider>(time);
            services.AddSingleton<ILoggerProvider>(logs);
        });
        using var first = await JoinAsync(server, "First");
        using var second = await JoinAsync(server, "Second");
        MessageEnvelope found = await first.ReceiveMessageAsync();
        Assert.True(ProtocolCodec.TryReadPayload(found, out MatchFoundPayload match));
        await first.ReceiveMessageAsync();
        await second.ReceiveMessageAsync();
        await second.ReceiveMessageAsync();

        time.FailNext = true;
        await first.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.RequestState, "s", new RequestStatePayload { MatchId = match.MatchId }));

        Assert.Equal(WebSocketCloseStatus.InternalServerError, await first.ReceiveCloseAsync());
        Assert.Equal(DisconnectReason.ServerError, await server.NextDisconnectAsync());
        Assert.Contains("handling a message failed", Assert.Single(logs.Failures));
        Assert.Equal(MessageTypes.OpponentDisconnected, (await second.ReceiveMessageAsync()).Type);

        using var back = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        Assert.Equal(MessageTypes.MatchFound, (await back.ReceiveMessageAsync()).Type);
        Assert.Equal(MessageTypes.OpponentReconnected, (await second.ReceiveMessageAsync()).Type);
    }

    private static async Task<ClientWebSocket> JoinAsync(RunningServer server, string username)
    {
        ClientWebSocket client = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync(username));
        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        Assert.Equal(MessageTypes.QueueStatus, (await client.ReceiveMessageAsync()).Type);
        return client;
    }

    private sealed class BrokenOnce : IMatchRandom
    {
        private bool _broken = true;

        public bool FirstPlayerIsWhite()
        {
            if (!_broken) return true;

            _broken = false;
            throw new InvalidOperationException("Broken on purpose.");
        }
    }

    /// <summary>The system's time, which fails once when a test asks for it.</summary>
    private sealed class FailingTime : TimeProvider
    {
        private volatile bool _failNext;

        public bool FailNext
        {
            set => _failNext = value;
        }

        public override long GetTimestamp()
        {
            if (!_failNext) return base.GetTimestamp();

            _failNext = false;
            throw new InvalidOperationException("Broken on purpose.");
        }
    }
}
