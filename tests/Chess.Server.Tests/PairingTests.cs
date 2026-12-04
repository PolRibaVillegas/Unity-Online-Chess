using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;
using Chess.Server.Networking;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>Pairing, leaving and disconnecting, through real sockets.</summary>
public class PairingTests
{
    /// <summary>Always gives the same answer, so a test can know who plays white.</summary>
    private sealed class FixedRandom : IMatchRandom
    {
        private readonly bool _firstIsWhite;

        public FixedRandom(bool firstIsWhite) => _firstIsWhite = firstIsWhite;

        public bool FirstPlayerIsWhite() => _firstIsWhite;
    }

    [Fact]
    public async Task TwoPlayers_GetMatchFoundWithOppositeColorsAndTheOtherPlayersData()
    {
        await using var server = await RunningServer.StartAsync();
        using var first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        using var second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));

        await JoinAsync(first);
        Assert.Equal(1, server.Queue.Count);
        await SendAsync(second, MessageTypes.QueueJoin, "j2");

        // The joiner's reply comes first, then the match.
        MessageEnvelope status = await second.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.QueueStatus, status.Type);
        Assert.Equal("j2", status.Id);
        MatchFoundPayload forSecond = await ReadAsync<MatchFoundPayload>(second, MessageTypes.MatchFound);
        MatchFoundPayload forFirst = await ReadAsync<MatchFoundPayload>(first, MessageTypes.MatchFound);

        Assert.Equal(forFirst.MatchId, forSecond.MatchId);
        Assert.Equal(32, forFirst.MatchId.Length);
        Assert.Equal(
            new[] { MatchColors.Black, MatchColors.White },
            new[] { forFirst.Color, forSecond.Color }.OrderBy(color => color).ToArray());
        Assert.Equal("Second", forFirst.OpponentName);
        Assert.Equal("First", forSecond.OpponentName);
        Assert.Equal(1200, forFirst.OpponentElo);
        Assert.Equal(300, forFirst.TimeControl.InitialSeconds);
        Assert.Equal(0, forFirst.TimeControl.IncrementSeconds);
        Assert.Equal(10, forFirst.TimeControl.FirstMoveGraceSeconds);
        Assert.Equal(0, server.Queue.Count);
        Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task MatchFound_HasNoRequestId()
    {
        await using var server = await RunningServer.StartAsync();
        using var first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        using var second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));
        await JoinAsync(first);
        await JoinAsync(second);

        MessageEnvelope found = await first.ReceiveMessageAsync();

        Assert.Equal(MessageTypes.MatchFound, found.Type);
        Assert.Null(found.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheRandomChoiceDecidesWhoPlaysWhite(bool firstIsWhite)
    {
        await using var server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<IMatchRandom>(new FixedRandom(firstIsWhite)));
        using var first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        using var second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));

        await JoinAsync(first);
        await JoinAsync(second);

        MatchFoundPayload forFirst = await ReadAsync<MatchFoundPayload>(first, MessageTypes.MatchFound);
        MatchFoundPayload forSecond = await ReadAsync<MatchFoundPayload>(second, MessageTypes.MatchFound);
        Assert.Equal(firstIsWhite ? MatchColors.White : MatchColors.Black, forFirst.Color);
        Assert.Equal(firstIsWhite ? MatchColors.Black : MatchColors.White, forSecond.Color);
    }

    [Fact]
    public void TheSystemRandom_GivesBothColors()
    {
        var random = new SystemMatchRandom();

        bool[] results = Enumerable.Range(0, 200).Select(_ => random.FirstPlayerIsWhite()).ToArray();

        Assert.Contains(true, results);
        Assert.Contains(false, results);
    }

    [Fact]
    public async Task ThreePlayers_TheFirstTwoPairAndTheThirdWaits()
    {
        await using var server = await RunningServer.StartAsync();
        using var first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        using var second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));
        using var third = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Third"));

        await JoinAsync(first);
        await JoinAsync(second);
        await JoinAsync(third);

        Assert.Equal(1, server.Queue.Count);
        Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
        MatchFoundPayload forFirst = await ReadAsync<MatchFoundPayload>(first, MessageTypes.MatchFound);
        Assert.Equal("Second", forFirst.OpponentName);

        // Nothing but the ping reply is waiting for the third player.
        await third.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task CancelBeforeAnotherPlayerJoins_PairsNobody()
    {
        await using var server = await RunningServer.StartAsync();
        using var first = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("First"));
        using var second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));
        await JoinAsync(first);
        Assert.False(await LeaveQueueAsync(first));

        Assert.True(await JoinAsync(second));

        Assert.Equal(1, server.Queue.Count);
        Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
        await first.AssertAnswersPingAsync();
        await second.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task PlayerInAMatch_CannotJoinTheQueue()
    {
        await using var server = await RunningServer.StartAsync();
        var (first, second) = await PairAsync(server);
        using (first)
        using (second)
        {
            await SendAsync(first, MessageTypes.QueueJoin, "j9");

            await AssertErrorAsync(first, "j9", ErrorCodes.AlreadyInMatch);
            Assert.Equal(0, server.Queue.Count);
            Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
        }
    }

    [Fact]
    public async Task LeavingTheQueueInAMatch_KeepsTheMatch()
    {
        await using var server = await RunningServer.StartAsync();
        var (first, second) = await PairAsync(server);
        using (first)
        using (second)
        {
            Assert.False(await LeaveQueueAsync(first));

            Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
        }
    }

    [Fact]
    public async Task LeavingTheMatch_EndsItForBothAndBothCanSearchAgain()
    {
        await using var server = await RunningServer.StartAsync();
        var (first, second) = await PairAsync(server);
        using (first)
        using (second)
        {
            await SendAsync(first, MessageTypes.MatchLeave, "m1");

            MessageEnvelope reply = await first.ReceiveMessageAsync();
            Assert.Equal(MessageTypes.MatchEnded, reply.Type);
            Assert.Equal("m1", reply.Id);
            Assert.True(ProtocolCodec.TryReadPayload(reply, out MatchEndedPayload mine));
            Assert.Equal(MatchEndReasons.YouLeft, mine.Reason);

            MessageEnvelope notice = await second.ReceiveMessageAsync();
            Assert.Equal(MessageTypes.MatchEnded, notice.Type);
            Assert.Null(notice.Id);
            Assert.True(ProtocolCodec.TryReadPayload(notice, out MatchEndedPayload theirs));
            Assert.Equal(MatchEndReasons.OpponentLeft, theirs.Reason);
            Assert.Equal(mine.MatchId, theirs.MatchId);
            Assert.Equal(0, server.Matchmaker.ActiveMatchCount);

            // Both are free: searching again makes a new match.
            Assert.True(await JoinAsync(first));
            Assert.True(await JoinAsync(second));
            MatchFoundPayload again = await ReadAsync<MatchFoundPayload>(second, MessageTypes.MatchFound);
            Assert.NotEqual(mine.MatchId, again.MatchId);
        }
    }

    [Fact]
    public async Task LeavingWithoutAMatch_IsAnError()
    {
        await using var server = await RunningServer.StartAsync();
        using var client = await server.ConnectAuthenticatedAsync();

        await SendAsync(client, MessageTypes.MatchLeave, "m2");

        await AssertErrorAsync(client, "m2", ErrorCodes.NoMatch);
        await client.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task OpponentDisconnecting_EndsTheMatchAndFreesThePlayer()
    {
        await using var server = await RunningServer.StartAsync();
        var (first, second) = await PairAsync(server);
        using (first)
        using (second)
        {
            using var timeout = TestClient.Timeout();
            await first.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);

            await AssertMatchEndedAsync(second, MatchEndReasons.OpponentDisconnected);
            Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
            Assert.True(await JoinAsync(second));
        }
    }

    [Fact]
    public async Task OpponentsLoginBeingReplaced_EndsTheMatch()
    {
        await using var server = await RunningServer.StartAsync();
        string firstToken = await server.CreateSessionAsync("First");
        var (first, second) = await PairAsync(server, firstToken);
        using (first)
        using (second)
        {
            using var replacement = await server.ConnectAuthenticatedAsync(
                await server.CreateSessionAsync("First"));

            Assert.Equal(WebSocketCloseStatusOf(SocketCloseCodes.Replaced), await first.ReceiveCloseAsync());
            await AssertMatchEndedAsync(second, MatchEndReasons.OpponentDisconnected);

            // The replacement is not in the old match, so it can search.
            Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
            Assert.True(await JoinAsync(replacement));
        }
    }

    [Fact]
    public async Task OpponentLoggingOut_EndsTheMatch()
    {
        await using var server = await RunningServer.StartAsync();
        string firstToken = await server.CreateSessionAsync("First");
        var (first, second) = await PairAsync(server, firstToken);
        using (first)
        using (second)
        {
            await server.LogOutAsync(firstToken);

            await AssertMatchEndedAsync(second, MatchEndReasons.OpponentDisconnected);
            Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
        }
    }

    [Fact]
    public async Task SilentOpponent_EndsTheMatchWhenTheHeartbeatTimesOut()
    {
        await using var server = await RunningServer.StartAsync(heartbeatTimeout: "00:00:04");
        var (first, second) = await PairAsync(server);
        using (first)
        using (second)
        {
            // Only the second player keeps talking, so only the first one times out.
            using var timeout = TestClient.Timeout();
            Task pinger = Task.Run(async () =>
            {
                try
                {
                    while (true)
                    {
                        await second.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping, "p"));
                        await Task.Delay(300, timeout.Token);
                    }
                }
                catch (OperationCanceledException)
                {
                }
            });

            MessageEnvelope message;
            do
            {
                message = await second.ReceiveMessageAsync();
            }
            while (message.Type == MessageTypes.Pong);
            timeout.Cancel();
            await pinger;

            Assert.Equal(MessageTypes.MatchEnded, message.Type);
            Assert.True(ProtocolCodec.TryReadPayload(message, out MatchEndedPayload ended));
            Assert.Equal(MatchEndReasons.OpponentDisconnected, ended.Reason);
            Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
        }
    }

    [Fact]
    public async Task ServerShutdown_DoesNotTellEitherPlayerThatTheOpponentDisconnected()
    {
        await using var server = await RunningServer.StartAsync();
        var (first, second) = await PairAsync(server);
        using (first)
        using (second)
        {
            // The stop may wait for the clients to answer the close, so it runs while they read.
            Task stopping = server.StopAsync();

            // The first message each player gets is the close, never "match_ended".
            Assert.Equal(WebSocketCloseStatus.EndpointUnavailable, await first.ReceiveCloseAsync());
            Assert.Equal(WebSocketCloseStatus.EndpointUnavailable, await second.ReceiveCloseAsync());
            await stopping.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
        }
    }

    /// <summary>Two authenticated, paired clients. Both have read their "match_found" and "match_state".</summary>
    private static async Task<(ClientWebSocket First, ClientWebSocket Second)> PairAsync(
        RunningServer server, string? firstToken = null)
    {
        ClientWebSocket first = await server.ConnectAuthenticatedAsync(
            firstToken ?? await server.CreateSessionAsync("First"));
        ClientWebSocket second = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Second"));
        await JoinAsync(first);
        await JoinAsync(second);
        await ReadAsync<MatchFoundPayload>(first, MessageTypes.MatchFound);
        await ReadAsync<MatchFoundPayload>(second, MessageTypes.MatchFound);
        await ReadAsync<MatchStatePayload>(first, MessageTypes.MatchState);
        await ReadAsync<MatchStatePayload>(second, MessageTypes.MatchState);
        return (first, second);
    }

    private static Task SendAsync(ClientWebSocket client, string type, string id) =>
        client.SendTextAsync(ProtocolCodec.Encode(type, id));

    private static Task<bool> JoinAsync(ClientWebSocket client) => StatusAsync(client, MessageTypes.QueueJoin);

    private static Task<bool> LeaveQueueAsync(ClientWebSocket client) => StatusAsync(client, MessageTypes.QueueLeave);

    // The "queue_status" reply to a join or a leave. Reads only that message.
    private static async Task<bool> StatusAsync(ClientWebSocket client, string type)
    {
        await SendAsync(client, type, "s1");
        MessageEnvelope reply = await client.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.QueueStatus, reply.Type);
        Assert.Equal("s1", reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out QueueStatusPayload status));
        return status.Searching;
    }

    private static async Task<T> ReadAsync<T>(ClientWebSocket client, string type) where T : class
    {
        MessageEnvelope message = await client.ReceiveMessageAsync();
        Assert.Equal(type, message.Type);
        Assert.True(ProtocolCodec.TryReadPayload(message, out T payload));
        return payload;
    }

    private static async Task AssertMatchEndedAsync(ClientWebSocket client, string reason)
    {
        MatchEndedPayload ended = await ReadAsync<MatchEndedPayload>(client, MessageTypes.MatchEnded);
        Assert.Equal(reason, ended.Reason);
    }

    private static async Task AssertErrorAsync(ClientWebSocket client, string id, string code)
    {
        MessageEnvelope reply = await client.ReceiveMessageAsync();

        Assert.Equal(MessageTypes.Error, reply.Type);
        Assert.Equal(id, reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out ErrorPayload error));
        Assert.Equal(code, error.Code);
    }

    private static WebSocketCloseStatus WebSocketCloseStatusOf(int code) => (WebSocketCloseStatus)code;
}
