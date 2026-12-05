using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>Playing a match through real sockets.</summary>
public class GameTests
{
    private sealed class FirstIsWhite : IMatchRandom
    {
        public bool FirstPlayerIsWhite() => true;
    }

    private sealed record Game(
        RunningServer Server, ClientWebSocket White, ClientWebSocket Black, string MatchId, MatchStatePayload Start,
        FakeTime Time)
        : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            White.Dispose();
            Black.Dispose();
            await Server.DisposeAsync();
        }
    }

    [Fact]
    public async Task Pairing_SendsBothPlayersTheStartingState()
    {
        await using Game game = await StartAsync();

        Assert.Equal(game.MatchId, game.Start.MatchId);
        Assert.Equal("rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1", game.Start.StartFen);
        Assert.Equal(game.Start.StartFen, game.Start.Fen);
        Assert.Empty(game.Start.Moves);
        Assert.Equal(MatchStatuses.Ongoing, game.Start.Status);
    }

    [Fact]
    public async Task ALegalMove_ReachesBothPlayers()
    {
        await using Game game = await StartAsync();

        await MoveAsync(game.White, game.MatchId, "e2", "e4", id: "mv");

        MessageEnvelope mine = await game.White.ReceiveMessageAsync();
        MessageEnvelope theirs = await game.Black.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.MoveApplied, mine.Type);
        Assert.Equal("mv", mine.Id);
        Assert.Equal(MessageTypes.MoveApplied, theirs.Type);
        Assert.Null(theirs.Id);
        Assert.True(ProtocolCodec.TryReadPayload(theirs, out MoveAppliedPayload applied));
        Assert.Equal(1, applied.Ply);
        Assert.Equal("e2", applied.From);
        Assert.Equal("e4", applied.To);
        Assert.Null(applied.Promotion);
    }

    [Theory]
    [InlineData(true, "e2", "e5", MoveRejectReasons.IllegalMove)]
    [InlineData(false, "e7", "e5", MoveRejectReasons.NotYourTurn)]
    public async Task ARefusedMove_IsAnsweredWithTheStateAndTheOpponentSeesNothing(
        bool white, string from, string to, string reason)
    {
        await using Game game = await StartAsync();
        ClientWebSocket sender = white ? game.White : game.Black;
        ClientWebSocket other = white ? game.Black : game.White;

        await MoveAsync(sender, game.MatchId, from, to, id: "bad");

        MessageEnvelope rejected = await sender.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.MoveRejected, rejected.Type);
        Assert.Equal("bad", rejected.Id);
        Assert.True(ProtocolCodec.TryReadPayload(rejected, out MoveRejectedPayload payload));
        Assert.Equal(reason, payload.Reason);

        MessageEnvelope state = await sender.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.MatchState, state.Type);
        Assert.Null(state.Id);
        Assert.True(ProtocolCodec.TryReadPayload(state, out MatchStatePayload match));
        Assert.Equal(game.Start.Fen, match.Fen);
        await other.AssertAnswersPingAsync();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"matchId\":\"x\",\"from\":\"e2\"}")]
    [InlineData("{\"matchId\":\"x\",\"from\":null,\"to\":\"e4\"}")]
    [InlineData("{\"matchId\":\"x\",\"from\":{\"a\":1},\"to\":\"e4\"}")]
    [InlineData("{\"matchId\":\"x\",\"from\":\"e2\",\"to\":[\"e4\"]}")]
    public async Task AMalformedMove_IsAnErrorAndTheMatchGoesOn(string payload)
    {
        await using Game game = await StartAsync();

        await game.White.SendTextAsync("{\"type\":\"move\",\"id\":\"x1\",\"payload\":" + payload + "}");

        await AssertErrorAsync(game.White, "x1", ErrorCodes.InvalidPayload);
        await MoveAsync(game.White, game.MatchId, "e2", "e4");
        Assert.Equal(1, (await ReadAsync<MoveAppliedPayload>(game.Black, MessageTypes.MoveApplied)).Ply);
    }

    [Fact]
    public async Task AMoveForAnotherMatch_IsRefused()
    {
        await using Game game = await StartAsync();

        await MoveAsync(game.White, "some-other-match", "e2", "e4", id: "old");

        await AssertErrorAsync(game.White, "old", ErrorCodes.NoMatch);
        await game.Black.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task APlayerOutsideTheMatch_CannotMoveInIt()
    {
        await using Game game = await StartAsync();
        using var outsider = await game.Server.ConnectAuthenticatedAsync(
            await game.Server.CreateSessionAsync("Outsider"));

        await MoveAsync(outsider, game.MatchId, "e2", "e4", id: "hack");
        await AssertErrorAsync(outsider, "hack", ErrorCodes.NoMatch);
        await outsider.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.RequestState, "peek", new RequestStatePayload { MatchId = game.MatchId }));
        await AssertErrorAsync(outsider, "peek", ErrorCodes.NoMatch);

        await game.White.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task RequestState_ReturnsTheMovesPlayed()
    {
        await using Game game = await StartAsync();
        await PlayAsync(game, game.White, "e2", "e4");
        await PlayAsync(game, game.Black, "e7", "e5");

        await game.Black.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.RequestState, "st", new RequestStatePayload { MatchId = game.MatchId }));

        MessageEnvelope reply = await game.Black.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.MatchState, reply.Type);
        Assert.Equal("st", reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out MatchStatePayload state));
        Assert.Equal(new[] { "e2e4", "e7e5" }, state.Moves.Select(move => move.From + move.To).ToArray());
        Assert.Equal(game.Start.Fen, state.StartFen);
        Assert.NotEqual(state.StartFen, state.Fen);
    }

    [Fact]
    public async Task Checkmate_EndsTheMatchForBothAndBothCanSearchAgain()
    {
        await using Game game = await StartAsync();
        await PlayAsync(game, game.White, "f2", "f3");
        await PlayAsync(game, game.Black, "e7", "e5");
        await PlayAsync(game, game.White, "g2", "g4");

        await PlayAsync(game, game.Black, "d8", "h4");

        foreach (ClientWebSocket player in new[] { game.White, game.Black })
        {
            GameOverPayload over = await ReadAsync<GameOverPayload>(player, MessageTypes.GameOver);
            Assert.Equal(game.MatchId, over.MatchId);
            Assert.Equal(GameResults.Black, over.Result);
            Assert.Equal(GameOverReasons.Checkmate, over.Reason);
        }

        Assert.Equal(0, game.Server.Matchmaker.ActiveMatchCount);
        await MoveAsync(game.White, game.MatchId, "a2", "a3", id: "late");
        await AssertErrorAsync(game.White, "late", ErrorCodes.NoMatch);
        await game.White.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin, "again"));
        Assert.True((await ReadAsync<QueueStatusPayload>(game.White, MessageTypes.QueueStatus)).Searching);
    }

    [Fact]
    public async Task TheClocks_TravelWithTheStateAndEachMove()
    {
        await using Game game = await StartAsync();
        Assert.Equal(300_000, game.Start.Clocks.White.MsLeft);
        Assert.Equal(10_000, game.Start.Clocks.White.GraceMsLeft);
        game.Time.Advance(TimeSpan.FromSeconds(13));

        await MoveAsync(game.White, game.MatchId, "e2", "e4");

        MoveAppliedPayload applied = await ReadAsync<MoveAppliedPayload>(game.Black, MessageTypes.MoveApplied);
        Assert.Equal(297_000, applied.Clocks.White.MsLeft);
        Assert.Equal(0, applied.Clocks.White.GraceMsLeft);
        Assert.Equal(300_000, applied.Clocks.Black.MsLeft);
        Assert.Equal(10_000, applied.Clocks.Black.GraceMsLeft);
    }

    [Fact]
    public async Task TheFlagTimer_EndsTheGameOfTheSideToMove()
    {
        await using Game game = await StartAsync();
        game.Time.Advance(TimeSpan.FromSeconds(100));
        await PlayAsync(game, game.White, "e2", "e4");

        // White's timer would have fired by now; only black's time counts.
        game.Time.Advance(TimeSpan.FromSeconds(309));
        Assert.Equal(1, game.Server.Matchmaker.ActiveMatchCount);
        game.Time.Advance(TimeSpan.FromSeconds(1));

        await AssertGameOverAsync(game, GameResults.White, GameOverReasons.Timeout);
    }

    [Theory]
    [InlineData(MessageTypes.Move)]
    [InlineData(MessageTypes.RequestState)]
    [InlineData(MessageTypes.Resign)]
    public async Task ARequestAfterTheTimeRanOut_EndsTheGameOnTime(string type)
    {
        await using Game game = await StartAsync();
        // The timer has not fired yet.
        game.Time.AdvanceWithoutTimers(TimeSpan.FromSeconds(311));

        object payload = type == MessageTypes.Move
            ? new MovePayload { MatchId = game.MatchId, From = "e2", To = "e4" }
            : type == MessageTypes.Resign
                ? new MatchActionPayload { MatchId = game.MatchId }
                : new RequestStatePayload { MatchId = game.MatchId };
        await game.White.SendTextAsync(ProtocolCodec.Encode(type, "late", payload));

        await AssertGameOverAsync(game, GameResults.Black, GameOverReasons.Timeout);
        if (type != MessageTypes.Move)
        {
            await AssertErrorAsync(game.White, "late", ErrorCodes.NoMatch);
        }

        await game.White.AssertAnswersPingAsync();
        await game.Black.AssertAnswersPingAsync();
    }

    [Theory]
    [InlineData(true, GameResults.Black)]
    [InlineData(false, GameResults.White)]
    public async Task Resigning_EndsTheGameForBoth(bool white, string result)
    {
        await using Game game = await StartAsync();

        await ActAsync(white ? game.White : game.Black, MessageTypes.Resign, game.MatchId);

        await AssertGameOverAsync(game, result, GameOverReasons.Resignation);
    }

    [Fact]
    public async Task AnAcceptedDrawOffer_EndsTheGame()
    {
        await using Game game = await StartAsync();
        await ActAsync(game.White, MessageTypes.DrawOffer, game.MatchId, "offer");

        MessageEnvelope mine = await game.White.ReceiveMessageAsync();
        Assert.Equal(MessageTypes.DrawOffered, mine.Type);
        Assert.Equal("offer", mine.Id);
        DrawOfferedPayload theirs = await ReadAsync<DrawOfferedPayload>(game.Black, MessageTypes.DrawOffered);
        Assert.Equal(MatchColors.White, theirs.By);

        await game.Black.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.RequestState, "st", new RequestStatePayload { MatchId = game.MatchId }));
        MatchStatePayload state = await ReadAsync<MatchStatePayload>(game.Black, MessageTypes.MatchState);
        Assert.Equal(MatchColors.White, state.DrawOfferBy);

        await ActAsync(game.Black, MessageTypes.DrawAccept, game.MatchId);

        await AssertGameOverAsync(game, GameResults.Draw, GameOverReasons.DrawAgreement);
    }

    [Fact]
    public async Task ADeclinedDrawOffer_IsToldToBothAndCannotBeRepeatedAtOnce()
    {
        await using Game game = await StartAsync();
        await ActAsync(game.White, MessageTypes.DrawOffer, game.MatchId);
        await ReadAsync<DrawOfferedPayload>(game.White, MessageTypes.DrawOffered);
        await ReadAsync<DrawOfferedPayload>(game.Black, MessageTypes.DrawOffered);

        await ActAsync(game.Black, MessageTypes.DrawDecline, game.MatchId);
        await ReadAsync<DrawDeclinedPayload>(game.White, MessageTypes.DrawDeclined);
        await ReadAsync<DrawDeclinedPayload>(game.Black, MessageTypes.DrawDeclined);

        await ActAsync(game.White, MessageTypes.DrawOffer, game.MatchId, "again");
        await AssertErrorAsync(game.White, "again", ErrorCodes.DrawOfferNotAllowed);
        await game.Black.AssertAnswersPingAsync();
        Assert.Equal(1, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Theory]
    [InlineData(MessageTypes.DrawAccept)]
    [InlineData(MessageTypes.DrawDecline)]
    public async Task AnsweringWithoutAnOffer_IsAnError(string type)
    {
        await using Game game = await StartAsync();

        await ActAsync(game.White, type, game.MatchId, "none");

        await AssertErrorAsync(game.White, "none", ErrorCodes.NoDrawOffer);
        Assert.Equal(1, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Theory]
    [InlineData(MessageTypes.Resign)]
    [InlineData(MessageTypes.DrawOffer)]
    [InlineData(MessageTypes.DrawAccept)]
    [InlineData(MessageTypes.DrawDecline)]
    public async Task AMatchAction_NeedsThisMatch(string type)
    {
        await using Game game = await StartAsync();

        await game.White.SendTextAsync(ProtocolCodec.Encode(type, "empty"));
        await AssertErrorAsync(game.White, "empty", ErrorCodes.InvalidPayload);
        await ActAsync(game.White, type, "some-other-match", "other");
        await AssertErrorAsync(game.White, "other", ErrorCodes.NoMatch);

        await game.Black.AssertAnswersPingAsync();
        Assert.Equal(1, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task ResigningAfterTheTimeRanOut_EndsTheGameOnTime()
    {
        await using Game game = await StartAsync();
        game.Time.AdvanceWithoutTimers(TimeSpan.FromSeconds(311));

        // Black resigns, but white's time was already gone.
        await ActAsync(game.Black, MessageTypes.Resign, game.MatchId, "late");

        await AssertGameOverAsync(game, GameResults.Black, GameOverReasons.Timeout);
        await AssertErrorAsync(game.Black, "late", ErrorCodes.NoMatch);
    }

    // ---- Every way a game can end on its own. ----

    [Theory]
    [InlineData("7k/8/5K2/8/8/8/8/6Q1 w - - 0 1", "g1", "g6", GameOverReasons.Stalemate)]
    [InlineData("7k/8/8/8/8/8/1r6/K7 w - - 0 1", "a1", "b2", GameOverReasons.InsufficientMaterial)]
    [InlineData("7k/8/8/8/8/8/8/KR6 w - - 99 80", "b1", "b2", GameOverReasons.FiftyMoves)]
    public async Task AnAutomaticDraw_ReachesBothPlayers(string fen, string from, string to, string reason)
    {
        await using Game game = await StartAsync(fen);

        await PlayAsync(game, game.White, from, to);

        await AssertGameOverAsync(game, GameResults.Draw, reason);
    }

    [Fact]
    public async Task TheThirdRepetition_ReachesBothPlayers()
    {
        await using Game game = await StartAsync();

        for (int i = 0; i < 2; i++)
        {
            await PlayAsync(game, game.White, "g1", "f3");
            await PlayAsync(game, game.Black, "g8", "f6");
            await PlayAsync(game, game.White, "f3", "g1");
            await PlayAsync(game, game.Black, "f6", "g8");
        }

        await AssertGameOverAsync(game, GameResults.Draw, GameOverReasons.ThreefoldRepetition);
    }

    [Fact]
    public async Task ATimeoutWithoutMatingMaterial_IsADrawForBoth()
    {
        // White has the queen and runs out of time; black has only the king.
        await using Game game = await StartAsync("4k3/8/8/8/8/8/8/Q3K3 w - - 0 1", initialSeconds: "10");

        game.Time.Advance(TimeSpan.FromSeconds(20));

        await AssertGameOverAsync(game, GameResults.Draw, GameOverReasons.TimeoutInsufficientMaterial);
    }

    // ---- Messages a changed client could send. ----

    [Theory]
    [InlineData("\"z9\"", "\"e4\"", "null")]
    [InlineData("5", "\"e4\"", "null")]
    [InlineData("\"e2\"", "\"e4\"", "\"king\"")]
    public async Task ANonsenseMove_IsRejectedAndChangesNothing(string from, string to, string promotion)
    {
        await using Game game = await StartAsync();

        await game.White.SendTextAsync(
            "{\"type\":\"move\",\"id\":\"x1\",\"payload\":{\"matchId\":\"" + game.MatchId + "\",\"from\":" +
            from + ",\"to\":" + to + ",\"promotion\":" + promotion + "}}");

        await ReadAsync<MoveRejectedPayload>(game.White, MessageTypes.MoveRejected);
        MatchStatePayload state = await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);
        Assert.Equal(game.Start.Fen, state.Fen);
        Assert.Empty(state.Moves);
        await game.Black.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task ARepeatedMoveMessage_IsNotPlayedTwice()
    {
        await using Game game = await StartAsync();
        await PlayAsync(game, game.White, "e2", "e4");

        await MoveAsync(game.White, game.MatchId, "e2", "e4", id: "again");

        MoveRejectedPayload rejected = await ReadAsync<MoveRejectedPayload>(game.White, MessageTypes.MoveRejected);
        Assert.Equal(MoveRejectReasons.NotYourTurn, rejected.Reason);
        MatchStatePayload state = await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);
        Assert.Single(state.Moves);
        await game.Black.AssertAnswersPingAsync();
    }

    [Theory]
    [InlineData(MessageTypes.Resign)]
    [InlineData(MessageTypes.DrawOffer)]
    [InlineData(MessageTypes.DrawAccept)]
    [InlineData(MessageTypes.DrawDecline)]
    public async Task APlayerOutsideTheMatch_CannotActInIt(string type)
    {
        await using Game game = await StartAsync();
        using var outsider = await game.Server.ConnectAuthenticatedAsync(
            await game.Server.CreateSessionAsync("Outsider"));

        await ActAsync(outsider, type, game.MatchId, "hack");

        await AssertErrorAsync(outsider, "hack", ErrorCodes.NoMatch);
        await game.White.AssertAnswersPingAsync();
        await game.Black.AssertAnswersPingAsync();
        Assert.Equal(1, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Theory]
    [InlineData(MessageTypes.Resign)]
    [InlineData(MessageTypes.DrawOffer)]
    [InlineData(MessageTypes.DrawAccept)]
    [InlineData(MessageTypes.DrawDecline)]
    [InlineData(MessageTypes.RequestState)]
    public async Task AfterTheGame_ItsMessagesAreRefused(string type)
    {
        await using Game game = await StartAsync();
        await ActAsync(game.White, MessageTypes.Resign, game.MatchId);
        await AssertGameOverAsync(game, GameResults.Black, GameOverReasons.Resignation);

        // "request_state" has the same payload as the actions.
        await ActAsync(game.Black, type, game.MatchId, "after");

        await AssertErrorAsync(game.Black, "after", ErrorCodes.NoMatch);
        await game.White.AssertAnswersPingAsync();
    }

    [Theory]
    [InlineData(MessageTypes.Move)]
    [InlineData(MessageTypes.Resign)]
    [InlineData(MessageTypes.DrawOffer)]
    [InlineData(MessageTypes.RequestState)]
    public async Task WithoutALogin_MatchMessagesAreRefused(string type)
    {
        await using Game game = await StartAsync();
        using var stranger = await game.Server.ConnectAsync();

        await stranger.SendTextAsync(ProtocolCodec.Encode(
            type, "anon", new MovePayload { MatchId = game.MatchId, From = "e2", To = "e4" }));

        await AssertErrorAsync(stranger, "anon", ErrorCodes.NotAuthenticated);
        await game.White.AssertAnswersPingAsync();
        Assert.Equal(1, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task TextThatIsNotAMessage_LeavesTheMatchRunning()
    {
        await using Game game = await StartAsync();

        await game.White.SendTextAsync("{\"type\":\"move\",");

        ErrorPayload error = await ReadAsync<ErrorPayload>(game.White, MessageTypes.Error);
        Assert.Equal(ErrorCodes.InvalidMessage, error.Code);
        await PlayAsync(game, game.White, "e2", "e4");
    }

    [Theory]
    [InlineData(WebSocketMessageType.Binary, 3)]
    [InlineData(WebSocketMessageType.Text, 9000)]
    public async Task AMessageThatClosesTheConnection_CountsAsADisconnection(WebSocketMessageType kind, int length)
    {
        await using Game game = await StartAsync();

        await game.White.SendBytesAsync(Enumerable.Repeat((byte)'a', length).ToArray(), kind);

        OpponentDisconnectedPayload disconnected =
            await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        Assert.Equal(game.MatchId, disconnected.MatchId);
        Assert.Equal(1, game.Server.Matchmaker.ActiveMatchCount);

        // Nobody came back within the time: Black wins.
        game.Time.Advance(Matchmaker.DisconnectLimit);
        await AssertGameOverForAsync(game.Black, GameResults.Black, GameOverReasons.Abandonment);
        Assert.Equal(0, game.Server.Matchmaker.ActiveMatchCount);
    }

    private static async Task AssertGameOverForAsync(ClientWebSocket player, string result, string reason)
    {
        GameOverPayload over = await ReadAsync<GameOverPayload>(player, MessageTypes.GameOver);
        Assert.Equal(result, over.Result);
        Assert.Equal(reason, over.Reason);
    }

    private static Task ActAsync(ClientWebSocket player, string type, string matchId, string id = "act") =>
        player.SendTextAsync(ProtocolCodec.Encode(type, id, new MatchActionPayload { MatchId = matchId }));

    private static async Task AssertGameOverAsync(Game game, string result, string reason)
    {
        foreach (ClientWebSocket player in new[] { game.White, game.Black })
        {
            GameOverPayload over = await ReadAsync<GameOverPayload>(player, MessageTypes.GameOver);
            Assert.Equal(result, over.Result);
            Assert.Equal(reason, over.Reason);
        }

        Assert.Equal(0, game.Server.Matchmaker.ActiveMatchCount);
    }

    private static async Task<Game> StartAsync(string? startFen = null, string? initialSeconds = null)
    {
        var time = new FakeTime();
        RunningServer server = await RunningServer.StartAsync(configureServices: services =>
        {
            services.AddSingleton<IMatchRandom>(new FirstIsWhite());
            services.AddSingleton<TimeProvider>(time);
            // Added last, so it replaces the server's own settings.
            services.AddSingleton(MatchSettings.Create(startFen, isDevelopment: true, initialSeconds));
        });
        ClientWebSocket white = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("White"));
        ClientWebSocket black = await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Black"));

        await white.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin, "w"));
        await ReadAsync<QueueStatusPayload>(white, MessageTypes.QueueStatus);
        await black.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin, "b"));
        await ReadAsync<QueueStatusPayload>(black, MessageTypes.QueueStatus);

        MatchFoundPayload found = await ReadAsync<MatchFoundPayload>(white, MessageTypes.MatchFound);
        await ReadAsync<MatchFoundPayload>(black, MessageTypes.MatchFound);
        MatchStatePayload start = await ReadAsync<MatchStatePayload>(white, MessageTypes.MatchState);
        await ReadAsync<MatchStatePayload>(black, MessageTypes.MatchState);

        return new Game(server, white, black, found.MatchId, start, time);
    }

    private static Task MoveAsync(
        ClientWebSocket player, string matchId, string from, string to, string id = "mv") =>
        player.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Move, id, new MovePayload { MatchId = matchId, From = from, To = to }));

    // Plays a move that must be accepted, and reads "move_applied" on both sides.
    private static async Task PlayAsync(Game game, ClientWebSocket player, string from, string to)
    {
        await MoveAsync(player, game.MatchId, from, to);
        await ReadAsync<MoveAppliedPayload>(game.White, MessageTypes.MoveApplied);
        await ReadAsync<MoveAppliedPayload>(game.Black, MessageTypes.MoveApplied);
    }

    private static async Task<T> ReadAsync<T>(ClientWebSocket client, string type) where T : class
    {
        MessageEnvelope message = await client.ReceiveMessageAsync();
        Assert.Equal(type, message.Type);
        Assert.True(ProtocolCodec.TryReadPayload(message, out T payload));
        return payload;
    }

    private static async Task AssertErrorAsync(ClientWebSocket client, string id, string code)
    {
        MessageEnvelope reply = await client.ReceiveMessageAsync();

        Assert.Equal(MessageTypes.Error, reply.Type);
        Assert.Equal(id, reply.Id);
        Assert.True(ProtocolCodec.TryReadPayload(reply, out ErrorPayload error));
        Assert.Equal(code, error.Code);
    }
}
