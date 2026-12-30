using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Auth;
using Chess.Server.Matchmaking;
using Chess.Server.Networking;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Chess.Server.Tests;

/// <summary>Watching a match: what a viewer gets, what they cannot do, and what the players notice.</summary>
public class WatchTests
{
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private sealed class FirstIsWhite : IMatchRandom
    {
        public bool FirstPlayerIsWhite() => true;
    }

    [Fact]
    public async Task AViewer_SeesTheMatchFromTheStateToTheResult()
    {
        await using Game game = await StartAsync();
        await MoveAsync(game, game.White, "e2", "e4");
        using ClientWebSocket viewer = await game.Server.ConnectAuthenticatedAsync();

        MessageEnvelope reply = await SendAsync(viewer, "w1", game.MatchId);
        Assert.Equal((MessageTypes.WatchState, "w1"), (reply.Type, reply.Id));
        WatchStatePayload state = Read<WatchStatePayload>(reply);
        Assert.Equal(("White", 1200, "Black", 1200), (state.White.Name, state.White.Elo, state.Black.Name, state.Black.Elo));
        Assert.Equal((game.MatchId, 300, 1), (state.State.MatchId, state.InitialSeconds, state.Viewers));
        PlayedMovePayload first = Assert.Single(state.State.Moves);
        Assert.Equal(("e4", 300_000L), (first.To, first.MsLeft));
        Assert.DoesNotContain("@", ProtocolCodec.Encode(reply));

        // The same news as the players.
        MoveAppliedPayload applied = await MoveAsync(game, game.Black, "e7", "e5");
        MoveAppliedPayload seen = await ReadAsync<MoveAppliedPayload>(viewer, MessageTypes.WatchMove);
        Assert.Equal((game.MatchId, 2, applied.Fen, applied.Clocks.Black.MsLeft),
            (seen.MatchId, seen.Ply, seen.Fen, seen.Clocks.Black.MsLeft));

        await ActAsync(game, game.White, MessageTypes.Resign);
        WatchOverPayload over = await ReadAsync<WatchOverPayload>(viewer, MessageTypes.WatchOver);
        Assert.Equal((game.MatchId, GameResults.Black, GameOverReasons.Resignation), (over.MatchId, over.Result, over.Reason));
        Assert.Equal((1184, 1216), (over.Elo.White.After, over.Elo.Black.After));

        // Watching is over: the viewer may play now.
        await viewer.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        Assert.True((await ReadAsync<QueueStatusPayload>(viewer, MessageTypes.QueueStatus)).Searching);
    }

    [Fact]
    public async Task ACheckmate_IsSentAsTheMoveAndThenTheResult()
    {
        await using Game game = await StartAsync();
        using ClientWebSocket viewer = await WatchAsync(game);
        await MoveAsync(game, game.White, "f2", "f3");
        await MoveAsync(game, game.Black, "e7", "e5");
        await MoveAsync(game, game.White, "g2", "g4");
        await MoveAsync(game, game.Black, "d8", "h4");

        var types = new List<string>();
        do
        {
            types.Add((await viewer.ReceiveMessageAsync()).Type);
        }
        while (types[^1] != MessageTypes.WatchOver);

        Assert.Equal(4, types.Count(type => type == MessageTypes.WatchMove));
        Assert.Equal(MessageTypes.WatchMove, types[^2]);
    }

    [Fact]
    public async Task AMatchThatEndsOnTime_TellsTheViewers()
    {
        await using Game game = await StartAsync();
        using ClientWebSocket viewer = await WatchAsync(game);

        game.Time.Advance(TimeSpan.FromSeconds(310));

        WatchOverPayload over = await ReadAsync<WatchOverPayload>(viewer, MessageTypes.WatchOver);
        Assert.Equal((GameOverReasons.Timeout, 0L), (over.Reason, over.Clocks.White.MsLeft));
    }

    [Fact]
    public async Task DrawOffers_StayBetweenThePlayers()
    {
        await using Game game = await StartAsync();
        using ClientWebSocket early = await WatchAsync(game);
        for (int i = 0; i < Match.MovesBetweenDrawOffers; i++)
        {
            await MoveAsync(game, game.White, i % 2 == 0 ? "g1" : "f3", i % 2 == 0 ? "f3" : "g1");
            await MoveAsync(game, game.Black, i % 2 == 0 ? "g8" : "f6", i % 2 == 0 ? "f6" : "g8");
            if (i < 1) continue;
            // A move that is not a repetition.
            string file = "abcde"[i].ToString();
            await MoveAsync(game, game.White, file + "2", file + "3");
            await MoveAsync(game, game.Black, file + "7", file + "6");
        }

        await ActAsync(game, game.White, MessageTypes.DrawOffer);
        await ReadAsync<DrawOfferedPayload>(game.Black, MessageTypes.DrawOffered);
        using ClientWebSocket late = await game.Server.ConnectAuthenticatedAsync(await game.Server.CreateSessionAsync("Late"));
        MessageEnvelope state = await SendAsync(late, "w", game.MatchId);
        Assert.Equal(MessageTypes.WatchState, state.Type);
        Assert.Null(Read<WatchStatePayload>(state).State.DrawOfferBy);
        await ActAsync(game, game.Black, MessageTypes.DrawDecline);
        await ReadAsync<DrawDeclinedPayload>(game.White, MessageTypes.DrawDeclined);

        await early.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping, "end"));
        string type;
        do
        {
            type = (await early.ReceiveMessageAsync()).Type;
            Assert.NotEqual(MessageTypes.DrawOffered, type);
            Assert.NotEqual(MessageTypes.DrawDeclined, type);
        }
        while (type != MessageTypes.Pong);
    }

    [Theory]
    [InlineData(MessageTypes.Resign)]
    [InlineData(MessageTypes.DrawOffer)]
    [InlineData(MessageTypes.DrawAccept)]
    [InlineData(MessageTypes.DrawDecline)]
    [InlineData(MessageTypes.RequestState)]
    [InlineData(MessageTypes.Move)]
    public async Task AViewer_CanOnlyWatch(string type)
    {
        await using Game game = await StartAsync();
        using ClientWebSocket viewer = await WatchAsync(game);
        object payload = type == MessageTypes.Move
            ? new MovePayload { MatchId = game.MatchId, From = "e2", To = "e4" }
            : new MatchActionPayload { MatchId = game.MatchId };

        await viewer.SendTextAsync(ProtocolCodec.Encode(type, "x", payload));

        MessageEnvelope reply = await ReadUntilAsync(viewer, MessageTypes.Error);
        Assert.Equal(("x", ErrorCodes.NoMatch), (reply.Id, Read<ErrorPayload>(reply).Code));
        // Nothing happened in the match.
        Assert.Equal(1, (await MoveAsync(game, game.White, "e2", "e4")).Ply);
    }

    [Fact]
    public async Task WhenPlayersLeaveAndReturn_TheViewersAreTold()
    {
        await using Game game = await StartAsync();
        using ClientWebSocket viewer = await WatchAsync(game);

        game.Black.Abort();
        WatchStatusPayload one = await ReadAsync<WatchStatusPayload>(viewer, MessageTypes.WatchStatus);
        Assert.Equal((null, 60_000L), (one.DisconnectMsLeft.White, one.DisconnectMsLeft.Black));
        await ReadUntilAsync(game.White, MessageTypes.OpponentDisconnected);

        game.Time.Advance(TimeSpan.FromSeconds(20));
        game.White.Abort();
        WatchStatusPayload both = await ReadAsync<WatchStatusPayload>(viewer, MessageTypes.WatchStatus);
        Assert.Equal((60_000L, 40_000L), (both.DisconnectMsLeft.White, both.DisconnectMsLeft.Black));
        // 10 of the 20 seconds were free.
        Assert.Equal(290_000, both.Clocks.White.MsLeft);

        // A viewer who arrives now sees the same.
        using ClientWebSocket late = await game.Server.ConnectAuthenticatedAsync(await game.Server.CreateSessionAsync("Late"));
        WatchStatePayload state = Read<WatchStatePayload>(await SendAsync(late, "w", game.MatchId));
        Assert.Equal((60_000L, 40_000L), (state.State.DisconnectMsLeft.White, state.State.DisconnectMsLeft.Black));

        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);
        WatchStatusPayload back = await ReadAsync<WatchStatusPayload>(viewer, MessageTypes.WatchStatus);
        Assert.Equal((null, 40_000L), (back.DisconnectMsLeft.White, back.DisconnectMsLeft.Black));
        // The player learns again how many are watching, after the match itself.
        await ReadUntilAsync(game.White, MessageTypes.MatchState);
        Assert.Equal(2, (await ReadAsync<ViewersPayload>(game.White, MessageTypes.Viewers)).Count);

        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);
        Assert.Null((await ReadAsync<WatchStatusPayload>(viewer, MessageTypes.WatchStatus)).DisconnectMsLeft);
    }

    [Fact]
    public async Task TheNumberOfViewers_IsToldToEverybody_AtMostOnceASecond()
    {
        await using Game game = await StartAsync();
        using ClientWebSocket first = await WatchAsync(game, "V1");
        foreach (ClientWebSocket client in new[] { game.White, game.Black, first })
        {
            ViewersPayload told = await ReadAsync<ViewersPayload>(client, MessageTypes.Viewers);
            Assert.Equal((game.MatchId, 1), (told.MatchId, told.Count));
        }

        // Two more come, one of them leaves: told once, a second after the last time.
        using ClientWebSocket second = await WatchAsync(game, "V2");
        using ClientWebSocket third = await WatchAsync(game, "V3");
        await second.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Unwatch));
        await second.AssertAnswersPingAsync();
        await game.White.AssertAnswersPingAsync();
        game.Time.Advance(OneSecond);
        Assert.Equal(2, (await ReadAsync<ViewersPayload>(game.White, MessageTypes.Viewers)).Count);
        Assert.Equal(2, (await ReadAsync<ViewersPayload>(third, MessageTypes.Viewers)).Count);

        // Nothing changed, so nothing is told.
        game.Time.Advance(OneSecond);
        await game.White.AssertAnswersPingAsync();

        // One who left gets no more news.
        await MoveAsync(game, game.White, "e2", "e4");
        await second.AssertAnswersPingAsync();

        // A lost connection stops watching too.
        first.Abort();
        third.Abort();
        Assert.Equal(1, (await ReadAsync<ViewersPayload>(game.Black, MessageTypes.Viewers, skip: 1)).Count);
        game.Time.Advance(OneSecond);
        ViewersPayload last;
        do
        {
            last = await ReadAsync<ViewersPayload>(game.White, MessageTypes.Viewers).WaitAsync(TimeSpan.FromSeconds(10));
            game.Time.Advance(OneSecond);
        }
        while (last.Count > 0);
    }

    [Fact]
    public async Task OneViewerForAnother_WithinASecond_LeavesNobodyWithAWrongNumber()
    {
        await using Game game = await StartAsync();
        using ClientWebSocket first = await WatchAsync(game, "V1");
        await ReadUntilAsync(first, MessageTypes.Viewers);
        using ClientWebSocket second = await game.Server.ConnectAuthenticatedAsync(await game.Server.CreateSessionAsync("V2"));
        Assert.Equal(2, Read<WatchStatePayload>(await SendAsync(second, "w", game.MatchId)).Viewers);
        await first.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Unwatch));
        await first.AssertAnswersPingAsync();

        game.Time.Advance(OneSecond);

        // The others knew that there was 1, but this viewer was told 2.
        Assert.Equal(1, (await ReadAsync<ViewersPayload>(second, MessageTypes.Viewers)).Count);
    }

    [Fact]
    public async Task APlayerWhoReturns_IsNotLeftWithAWrongNumber()
    {
        await using Game game = await StartAsync();
        using ClientWebSocket first = await WatchAsync(game, "V1");
        game.White.Abort();
        await ReadUntilAsync(game.Black, MessageTypes.OpponentDisconnected);
        using ClientWebSocket second = await WatchAsync(game, "V2");

        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);
        Assert.Equal(2, (await ReadAsync<ViewersPayload>(game.White, MessageTypes.Viewers)).Count);
        await second.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Unwatch));
        await ReadPongAsync(second);
        game.Time.Advance(OneSecond);

        Assert.Equal(1, (await ReadAsync<ViewersPayload>(game.White, MessageTypes.Viewers)).Count);
    }

    [Fact]
    public async Task ANewLogin_EndsTheWatchingOfTheOldOne()
    {
        await using Game game = await StartAsync();
        string token = await game.Server.CreateSessionAsync("Viewer");
        using ClientWebSocket old = await game.Server.ConnectAuthenticatedAsync(token);
        await SendAsync(old, "w", game.MatchId);

        using ClientWebSocket newer = await game.Server.ConnectAuthenticatedAsync(token);
        game.Time.Advance(OneSecond);

        Assert.Equal(0, (await ReadAsync<ViewersPayload>(game.White, MessageTypes.Viewers, skip: 1)).Count);
        await MoveAsync(game, game.White, "e2", "e4");
        await newer.AssertAnswersPingAsync();
        Assert.Equal(1, Read<WatchStatePayload>(await SendAsync(newer, "w", game.MatchId)).Viewers);
    }

    [Fact]
    public async Task ViewersWhoAreStuck_AreDroppedByAMove_AndEverybodyElseGetsIt()
    {
        await using Game game = await StartAsync();
        using var socket = new ClientWebSocket();
        // Nothing is ever sent to these two: their queues have room for the state, one number of
        // viewers and one move.
        ClientConnection[] stuck = { Stuck(game, socket, 1001), Stuck(game, socket, 1002) };
        foreach (ClientConnection viewer in stuck)
        {
            Assert.Equal(WatchOutcome.Watching, game.Server.Matchmaker.Watch(viewer, null, game.MatchId));
        }

        using ClientWebSocket normal = await WatchAsync(game);
        await MoveAsync(game, game.White, "e2", "e4");
        await MoveAsync(game, game.Black, "e7", "e5");
        await MoveAsync(game, game.White, "g1", "f3");

        Assert.All(stuck, viewer => Assert.True(viewer.IsClosing));
        Assert.Equal(3, (await ReadAsync<MoveAppliedPayload>(normal, MessageTypes.WatchMove, skip: 2)).Ply);
        game.Time.Advance(OneSecond);
        Assert.Equal(1, (await ReadAsync<ViewersPayload>(normal, MessageTypes.Viewers)).Count);
    }

    [Fact]
    public async Task WhatCannotBeWatched_IsRefused()
    {
        await using Game game = await StartAsync();
        using ClientWebSocket viewer = await game.Server.ConnectAuthenticatedAsync();

        await AssertRefusedAsync(viewer, "nothing", ErrorCodes.NoMatch);
        await AssertRefusedAsync(viewer, "", ErrorCodes.NoMatch);
        // Their own match, too.
        await AssertRefusedAsync(game.White, game.MatchId, ErrorCodes.AlreadyInMatch);

        await viewer.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Watch, "x", new object()));
        Assert.Equal(ErrorCodes.InvalidPayload,
            Read<ErrorPayload>(await ReadUntilAsync(viewer, MessageTypes.Error)).Code);

        await viewer.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        await AssertRefusedAsync(viewer, game.MatchId, ErrorCodes.AlreadySearching);
        await viewer.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueLeave));

        await ActAsync(game, game.White, MessageTypes.Resign);
        await ReadUntilAsync(game.White, MessageTypes.GameOver);
        await AssertRefusedAsync(viewer, game.MatchId, ErrorCodes.NoMatch);

        // Leaving without watching does nothing.
        await viewer.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Unwatch));
        await viewer.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task Searching_EndsTheWatching()
    {
        await using Game game = await StartAsync();
        using ClientWebSocket viewer = await WatchAsync(game);
        await viewer.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        await ReadUntilAsync(viewer, MessageTypes.QueueStatus);

        await MoveAsync(game, game.White, "e2", "e4");

        await viewer.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task AViewer_WatchesOneMatchAtATime()
    {
        await using Game game = await StartAsync();
        using ClientWebSocket thirdPlayer = await game.Server.ConnectAuthenticatedAsync(await game.Server.CreateSessionAsync("P3"));
        using ClientWebSocket fourthPlayer = await game.Server.ConnectAuthenticatedAsync(await game.Server.CreateSessionAsync("P4"));
        string other = await PairAsync(thirdPlayer, fourthPlayer);
        using ClientWebSocket viewer = await WatchAsync(game);

        Assert.Equal(other, Read<WatchStatePayload>(await SendAsync(viewer, "2", other)).State.MatchId);
        await MoveAsync(game, game.White, "e2", "e4");
        await thirdPlayer.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Move, null, new MovePayload { MatchId = other, From = "d2", To = "d4" }));

        Assert.Equal(other, (await ReadAsync<MoveAppliedPayload>(viewer, MessageTypes.WatchMove)).MatchId);

        // An answer that refuses leaves the viewer where they were.
        await AssertRefusedAsync(viewer, "nothing", ErrorCodes.NoMatch);
        await fourthPlayer.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Move, null, new MovePayload { MatchId = other, From = "d7", To = "d5" }));
        Assert.Equal(2, (await ReadAsync<MoveAppliedPayload>(viewer, MessageTypes.WatchMove)).Ply);
    }

    [Fact]
    public async Task AMatch_HasAtMostFiftyViewers()
    {
        await using Game game = await StartAsync();
        var viewers = new List<ClientWebSocket>();
        try
        {
            // From several addresses, because one can only have 20 connections.
            for (int i = 0; i <= Matchmaker.MaxViewers; i++)
            {
                ClientWebSocket viewer = await game.Server.ConnectAsync("203.0.113." + (i / 10 + 1));
                viewers.Add(viewer);
                await viewer.SendAuthAsync(await game.Server.CreateSessionAsync("V" + i.ToString("000")));
                await ReadUntilAsync(viewer, MessageTypes.AuthOk);
                if (i < Matchmaker.MaxViewers)
                    Assert.Equal(MessageTypes.WatchState, (await SendAsync(viewer, "w", game.MatchId)).Type);
            }

            await AssertRefusedAsync(viewers[^1], game.MatchId, ErrorCodes.TooManyViewers);
            // One who is already watching may ask again.
            Assert.Equal(MessageTypes.WatchState, (await SendAsync(viewers[0], "again", game.MatchId)).Type);

            await viewers[1].SendTextAsync(ProtocolCodec.Encode(MessageTypes.Unwatch));
            await ReadPongAsync(viewers[1]);
            Assert.Equal(MessageTypes.WatchState, (await SendAsync(viewers[^1], "w", game.MatchId)).Type);

            // Everybody gets the move.
            await MoveAsync(game, game.White, "e2", "e4");
            foreach (ClientWebSocket viewer in viewers.Where((_, i) => i != 1))
            {
                Assert.Equal(1, (await ReadAsync<MoveAppliedPayload>(viewer, MessageTypes.WatchMove)).Ply);
            }
        }
        finally
        {
            viewers.ForEach(viewer => viewer.Dispose());
        }
    }

    [Fact]
    public async Task AViewerWhoDoesNotRead_IsDisconnected_AndThePlayersGoOn()
    {
        await using Game game = await StartAsync("WebSocket:MessageBurst=1000000", "WebSocket:SendQueueCapacity=16");
        using ClientWebSocket viewer = await WatchAsync(game);
        Task<DisconnectReason> ended = game.Server.NextDisconnectAsync();

        // It asks again and again and never reads, until nothing more fits on the way to it.
        string watch = ProtocolCodec.Encode(MessageTypes.Watch, null, new WatchPayload { MatchId = game.MatchId });
        for (int i = 0; i < 200_000 && !ended.IsCompleted; i++)
        {
            try
            {
                await viewer.SendTextAsync(watch);
            }
            catch (Exception exception) when (exception is WebSocketException or OperationCanceledException)
            {
                break;
            }
        }

        Assert.Equal(DisconnectReason.SendQueueFull, await ended);
        Assert.Equal(1, (await MoveAsync(game, game.White, "e2", "e4")).Ply);
        game.Time.Advance(OneSecond);
        Assert.Equal(0, (await ReadAsync<ViewersPayload>(game.Black, MessageTypes.Viewers, skip: 1)).Count);
    }

    // ---- Helpers ----

    private sealed class Game : IAsyncDisposable
    {
        public RunningServer Server { get; init; } = null!;

        public FakeTime Time { get; init; } = null!;

        public string WhiteToken { get; init; } = "";

        public string BlackToken { get; init; } = "";

        public ClientWebSocket White { get; set; } = null!;

        public ClientWebSocket Black { get; set; } = null!;

        public string MatchId { get; set; } = "";

        public async ValueTask DisposeAsync()
        {
            White.Dispose();
            Black.Dispose();
            await Server.DisposeAsync();
        }
    }

    private static async Task<Game> StartAsync(params string[] settings)
    {
        var time = new FakeTime();
        RunningServer server = await RunningServer.StartAsync(configureServices: services =>
        {
            services.AddSingleton<IMatchRandom>(new FirstIsWhite());
            services.AddSingleton<TimeProvider>(time);
        }, settings: settings);
        string white = await server.CreateSessionAsync("White");
        string black = await server.CreateSessionAsync("Black");
        var game = new Game
        {
            Server = server, Time = time, WhiteToken = white, BlackToken = black,
            White = await server.ConnectAuthenticatedAsync(white),
            Black = await server.ConnectAuthenticatedAsync(black)
        };
        game.MatchId = await PairAsync(game.White, game.Black);
        return game;
    }

    private static ClientConnection Stuck(Game game, WebSocket socket, int userId)
    {
        var connection = new ClientConnection(
            "stuck" + userId, socket, Options.Create(new WebSocketServerOptions { SendQueueCapacity = 3 }), NullLogger.Instance);
        connection.Closing += game.Server.Matchmaker.ConnectionEnded;
        Assert.True(connection.TryAuthenticate(new AuthenticatedUser(userId, userId, "Stuck", 1200)));
        return connection;
    }

    private static async Task<string> PairAsync(ClientWebSocket white, ClientWebSocket black)
    {
        await white.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        await ReadUntilAsync(white, MessageTypes.QueueStatus);
        await black.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin));
        await ReadUntilAsync(white, MessageTypes.MatchState);
        return Read<MatchStatePayload>(await ReadUntilAsync(black, MessageTypes.MatchState)).MatchId;
    }

    private static async Task<ClientWebSocket> WatchAsync(Game game, string name = "Viewer")
    {
        ClientWebSocket viewer = await game.Server.ConnectAuthenticatedAsync(await game.Server.CreateSessionAsync(name));
        Assert.Equal(MessageTypes.WatchState, (await SendAsync(viewer, "w", game.MatchId)).Type);
        return viewer;
    }

    // Sends "watch" and returns its reply.
    private static async Task<MessageEnvelope> SendAsync(ClientWebSocket client, string id, string matchId)
    {
        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Watch, id, new WatchPayload { MatchId = matchId }));
        while (true)
        {
            MessageEnvelope message = await client.ReceiveMessageAsync();
            if (message.Id == id) return message;
        }
    }

    private static async Task AssertRefusedAsync(ClientWebSocket client, string matchId, string code)
    {
        MessageEnvelope reply = await SendAsync(client, Guid.NewGuid().ToString("N"), matchId);
        Assert.Equal(MessageTypes.Error, reply.Type);
        Assert.Equal(code, Read<ErrorPayload>(reply).Code);
    }

    private static async Task<MoveAppliedPayload> MoveAsync(Game game, ClientWebSocket player, string from, string to)
    {
        await player.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Move, "move", new MovePayload { MatchId = game.MatchId, From = from, To = to }));
        while (true)
        {
            MessageEnvelope message = await player.ReceiveMessageAsync();
            if (message.Id != "move") continue;

            Assert.Equal(MessageTypes.MoveApplied, message.Type);
            return Read<MoveAppliedPayload>(message);
        }
    }

    private static Task ActAsync(Game game, ClientWebSocket player, string type) =>
        player.SendTextAsync(ProtocolCodec.Encode(type, null, new MatchActionPayload { MatchId = game.MatchId }));

    private static async Task ReadPongAsync(ClientWebSocket client)
    {
        await client.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping));
        await ReadUntilAsync(client, MessageTypes.Pong);
    }

    /// <param name="skip">How many earlier messages of this type to pass over.</param>
    private static async Task<T> ReadAsync<T>(ClientWebSocket client, string type, int skip = 0) where T : class
    {
        for (int i = 0; i < skip; i++) await ReadUntilAsync(client, type);

        return Read<T>(await ReadUntilAsync(client, type));
    }

    private static T Read<T>(MessageEnvelope message) where T : class
    {
        Assert.True(ProtocolCodec.TryReadPayload(message, out T payload));
        return payload;
    }

    private static async Task<MessageEnvelope> ReadUntilAsync(ClientWebSocket client, string type)
    {
        while (true)
        {
            MessageEnvelope message = await client.ReceiveMessageAsync();
            if (message.Type == type) return message;
        }
    }
}
