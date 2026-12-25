using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Data;
using ChessClient.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ConnectionState = ChessClient.Net.ConnectionState;
using MatchmakingPlayer = Chess.Server.Tests.MatchmakingClientTests.MatchmakingPlayer;

namespace Chess.Server.Tests;

/// <summary>Matches that a stop of the server cuts off, and how the players hear about it.</summary>
public class ServerRestartTests
{
    [Fact]
    public async Task AMatch_IsOpenInTheDatabaseUntilItsResultIsSaved()
    {
        await using var server = await RunningServer.StartAsync();
        var (white, black, matchId) = await PairAsync(server);
        using var _1 = white;
        using var _2 = black;

        OpenMatch open = Assert.Single(await OpenMatchesAsync(server));
        Assert.Equal(matchId, open.Id);
        Assert.NotEqual(open.WhiteId, open.BlackId);
        Assert.False(open.WhiteTold || open.BlackTold);

        await ResignAsync(white, matchId);
        await ReadAsync<GameOverPayload>(black, MessageTypes.GameOver);

        Assert.Empty(await OpenMatchesAsync(server));
        Assert.Equal(1, await server.QueryAsync(db => db.Matches.CountAsync()));
    }

    [Fact]
    public async Task AfterARestart_EachPlayerIsToldOnce_AndNothingIsRated()
    {
        await using var server = await RunningServer.StartAsync();
        var (white, black, matchId) = await PairAsync(server);
        white.Dispose();
        black.Dispose();

        await server.RestartAsync();

        using (ClientWebSocket first = await LogInAsync(server, "First"))
        {
            Assert.Equal(matchId, (await ReadAsync<MatchAbandonedPayload>(first, MessageTypes.MatchAbandoned)).MatchId);
            await first.AssertAnswersPingAsync();
        }

        // The second login of the same player hears nothing, and the other one is still to be told.
        using ClientWebSocket again = await LogInAsync(server, "First");
        await again.AssertAnswersPingAsync();
        Assert.Single(await OpenMatchesAsync(server));

        // Also after one more restart.
        await server.RestartAsync();
        using ClientWebSocket firstLater = await LogInAsync(server, "First");
        await firstLater.AssertAnswersPingAsync();
        using ClientWebSocket second = await LogInAsync(server, "Second");
        Assert.Equal(matchId, (await ReadAsync<MatchAbandonedPayload>(second, MessageTypes.MatchAbandoned)).MatchId);
        await second.AssertAnswersPingAsync();

        Assert.Empty(await OpenMatchesAsync(server));
        Assert.Equal(0, await server.QueryAsync(db => db.Matches.CountAsync()));
        Assert.All(await server.QueryAsync(db => db.Users.ToListAsync()), user => Assert.Equal(1200, user.Elo));
    }

    [Fact]
    public async Task OtherPlayers_AreNotTold()
    {
        await using var server = await RunningServer.StartAsync();
        var (white, black, _) = await PairAsync(server);
        white.Dispose();
        black.Dispose();
        await server.RestartAsync();

        using ClientWebSocket other = await LogInAsync(server, "Other");

        await other.AssertAnswersPingAsync();
        Assert.Single(await OpenMatchesAsync(server));
    }

    [Fact]
    public async Task BothClients_ReconnectAndCanPlayANewMatch()
    {
        await using var server = await RunningServer.StartAsync();
        var settings = new ConnectionSettings { MatchReconnectDelay = TimeSpan.FromMilliseconds(100) };
        await using var first = await MatchmakingPlayer.StartAsync(server, "First", settings);
        await using var second = await MatchmakingPlayer.StartAsync(server, "Second", settings);
        await StartMatchAsync(first, second);
        string cutOff = first.Client.CurrentMatch.MatchId;

        await server.RestartAsync();

        foreach (MatchmakingPlayer player in new[] { first, second })
        {
            await player.WaitUntilAsync(() => player.Client.CanSearch, "the end of the match");
            Assert.Equal(MatchEndCause.ServerRestarted, Assert.Single(player.Ended));
        }

        await StartMatchAsync(first, second);
        Assert.NotEqual(cutOff, first.Client.CurrentMatch.MatchId);

        // Handles the refusal of the request that each client sent for its old match.
        await first.WaitUntilAsync(() => first.Received.Contains(MessageTypes.Error), "the refusal");
        Assert.Single(first.Ended);
        Assert.Empty(first.Problems);
    }

    [Fact]
    public async Task AMatchThatCannotBeRemembered_IsPlayedAndRatedAllTheSame()
    {
        var logs = new RecordingLogs();
        await using var server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<ILoggerProvider>(logs));
        using ClientWebSocket first = await LogInAsync(server, "First");
        using ClientWebSocket second = await LogInAsync(server, "Second");

        string matchId;
        using (server.LockDatabase())
        {
            matchId = await PairAsync(first, second);
        }

        Assert.Contains(logs.Failures, line => line.Contains("could not be remembered"));
        Assert.Empty(await OpenMatchesAsync(server));
        await ResignAsync(first, matchId);
        Assert.NotNull((await ReadAsync<GameOverPayload>(second, MessageTypes.GameOver)).Elo);
    }

    [Fact]
    public async Task AResultThatCouldNotBeSaved_IsNotReportedAsCutOffLater()
    {
        await using var server = await RunningServer.StartAsync();
        var (first, second, matchId) = await PairAsync(server);
        using var _1 = first;
        using var _2 = second;
        using (server.LockDatabase())
        {
            await ResignAsync(first, matchId);
            Assert.Null((await ReadAsync<GameOverPayload>(second, MessageTypes.GameOver)).Elo);
        }

        await ReadAsync<GameOverPayload>(first, MessageTypes.GameOver);
        Assert.Single(await OpenMatchesAsync(server));

        // The next match clears the old row.
        string next = await PairAsync(first, second);

        Assert.Equal(next, Assert.Single(await OpenMatchesAsync(server)).Id);

        // So only the newer match, still open, is reported after a restart.
        first.Dispose();
        second.Dispose();
        await server.RestartAsync();
        using ClientWebSocket later = await LogInAsync(server, "First");
        Assert.Equal(next, (await ReadAsync<MatchAbandonedPayload>(later, MessageTypes.MatchAbandoned)).MatchId);
        await later.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task BothPlayersLoggingInAtOnce_AreBothSaved()
    {
        await using var server = await RunningServer.StartAsync();
        var (white, black, matchId) = await PairAsync(server);
        white.Dispose();
        black.Dispose();
        await server.RestartAsync();
        string[] tokens = { await server.CreateSessionAsync("First"), await server.CreateSessionAsync("Second") };

        await Task.WhenAll(tokens.Select(token => Task.Run(async () =>
        {
            using ClientWebSocket client = await server.ConnectAuthenticatedAsync(token);
            Assert.Equal(matchId, (await ReadAsync<MatchAbandonedPayload>(client, MessageTypes.MatchAbandoned)).MatchId);
            await client.AssertAnswersPingAsync();
        })));

        Assert.Empty(await OpenMatchesAsync(server));
    }

    [Fact]
    public async Task AMatchThatFailsToStart_IsNotReportedLater()
    {
        var time = new BrokenTimers();
        await using var server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<TimeProvider>(time));
        using ClientWebSocket first = await LogInAsync(server, "First");
        using ClientWebSocket second = await LogInAsync(server, "Second");
        time.Broken = true;
        foreach (ClientWebSocket player in new[] { first, second })
        {
            await player.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
            await ReadAsync<QueueStatusPayload>(player, MessageTypes.QueueStatus);
        }

        Assert.Equal(WebSocketCloseStatus.InternalServerError, await first.ReceiveCloseAsync());
        Assert.Equal(WebSocketCloseStatus.InternalServerError, await second.ReceiveCloseAsync());
        string failed = Assert.Single(await OpenMatchesAsync(server)).Id;
        time.Broken = false;

        // The next match clears the row.
        var (third, fourth, next) = await PairAsync(server);
        using var _1 = third;
        using var _2 = fourth;
        Assert.NotEqual(failed, next);
        Assert.Equal(next, Assert.Single(await OpenMatchesAsync(server)).Id);
    }

    [Fact]
    public async Task ALockedDatabase_DoesNotStopTheLoginOfAPlayerToBeTold()
    {
        await using var server = await RunningServer.StartAsync();
        var (white, black, _) = await PairAsync(server);
        white.Dispose();
        black.Dispose();
        await server.RestartAsync();
        string token = await server.CreateSessionAsync("First");

        using ClientWebSocket client = await server.ConnectAsync();
        using (server.LockDatabase())
        {
            await client.SendAuthAsync(token);
            Assert.Equal(MessageTypes.AuthOk, (await client.ReceiveMessageAsync()).Type);
            await ReadAsync<MatchAbandonedPayload>(client, MessageTypes.MatchAbandoned);
            await client.AssertAnswersPingAsync();
        }

        // It could not be saved, so another restart tells them again.
        client.Dispose();
        await server.RestartAsync();
        using ClientWebSocket again = await LogInAsync(server, "First");
        await ReadAsync<MatchAbandonedPayload>(again, MessageTypes.MatchAbandoned);
    }

    private sealed class BrokenTimers : TimeProvider
    {
        public volatile bool Broken;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            Broken ? throw new InvalidOperationException("Broken on purpose.")
                : base.CreateTimer(callback, state, dueTime, period);
    }

    private static Task<List<OpenMatch>> OpenMatchesAsync(RunningServer server) =>
        server.QueryAsync(db => db.OpenMatches.ToListAsync());

    private static async Task<ClientWebSocket> LogInAsync(RunningServer server, string username) =>
        await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync(username));

    private static async Task<(ClientWebSocket First, ClientWebSocket Second, string MatchId)> PairAsync(
        RunningServer server)
    {
        ClientWebSocket first = await LogInAsync(server, "First");
        ClientWebSocket second = await LogInAsync(server, "Second");
        return (first, second, await PairAsync(first, second));
    }

    private static async Task<string> PairAsync(ClientWebSocket first, ClientWebSocket second)
    {
        ClientWebSocket[] players = { first, second };
        foreach (ClientWebSocket player in players)
        {
            await player.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
            await ReadAsync<QueueStatusPayload>(player, MessageTypes.QueueStatus);
        }

        string matchId = "";
        foreach (ClientWebSocket player in players)
        {
            matchId = (await ReadAsync<MatchFoundPayload>(player, MessageTypes.MatchFound)).MatchId;
            await ReadAsync<MatchStatePayload>(player, MessageTypes.MatchState);
        }

        return matchId;
    }

    private static async Task StartMatchAsync(MatchmakingPlayer first, MatchmakingPlayer second)
    {
        await first.WaitUntilAsync(() => first.Client.CanSearch, "the first client to be ready");
        await second.WaitUntilAsync(() => second.Client.CanSearch, "the second client to be ready");
        first.Client.Search();
        await first.WaitUntilAsync(() => first.Client.State == MatchmakingState.Searching, "the first search");
        second.Client.Search();
        await first.WaitUntilAsync(() => first.Client.State == MatchmakingState.InMatch, "the first match");
        await second.WaitUntilAsync(() => second.Client.State == MatchmakingState.InMatch, "the second match");
    }

    private static Task ResignAsync(ClientWebSocket player, string matchId) =>
        player.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, "r", new MatchActionPayload { MatchId = matchId }));

    private static async Task<T> ReadAsync<T>(ClientWebSocket client, string type) where T : class
    {
        MessageEnvelope message = await client.ReceiveMessageAsync();
        Assert.Equal(type, message.Type);
        Assert.True(ProtocolCodec.TryReadPayload(message, out T payload));
        return payload;
    }
}
