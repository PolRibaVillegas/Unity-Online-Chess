using System.Net.WebSockets;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>
/// One player offline during a match (roadmap section 7), through real sockets and with fake time.
/// </summary>
public class DisconnectTests
{
    private static readonly TimeSpan Limit = Matchmaker.DisconnectLimit;
    private static readonly TimeSpan OneMs = TimeSpan.FromMilliseconds(1);

    private sealed class FirstIsWhite : IMatchRandom
    {
        public bool FirstPlayerIsWhite() => true;
    }

    /// <summary>A match in progress. White and Black are replaced when a player logs in again.</summary>
    private sealed class Game : IAsyncDisposable
    {
        public Game(RunningServer server, FakeTime time, string whiteToken, string blackToken)
        {
            Server = server;
            Time = time;
            WhiteToken = whiteToken;
            BlackToken = blackToken;
        }

        public RunningServer Server { get; }

        public FakeTime Time { get; }

        public string WhiteToken { get; }

        public string BlackToken { get; }

        public ClientWebSocket White { get; set; } = null!;

        public ClientWebSocket Black { get; set; } = null!;

        public string MatchId { get; set; } = "";

        /// <summary>Every result the server decided, also those nobody was connected to receive.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<GameOverPayload> Results { get; } = new();

        public async ValueTask DisposeAsync()
        {
            White.Dispose();
            Black.Dispose();
            await Server.DisposeAsync();
        }
    }

    [Fact]
    public async Task APlayerWhoDoesNotReturn_LosesWhenTheTimerRunsOut()
    {
        await using Game game = await StartAsync();

        await DisconnectAsync(game.White);

        OpponentDisconnectedPayload disconnected =
            await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        Assert.Equal(game.MatchId, disconnected.MatchId);
        Assert.Equal(60_000, disconnected.MsLeft);

        game.Time.Advance(Limit - OneMs);
        await game.Black.AssertAnswersPingAsync();
        Assert.Equal(1, game.Server.Matchmaker.ActiveMatchCount);

        game.Time.Advance(OneMs);
        GameOverPayload over = await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver);
        Assert.Equal(GameResults.Black, over.Result);
        Assert.Equal(GameOverReasons.Abandonment, over.Reason);
        Assert.Equal(game.MatchId, over.MatchId);
        Assert.False(over.Missed);
        Assert.Equal(0, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task APlayerWhoReturns_GetsTheMatchBackAndTheOpponentIsTold()
    {
        await using Game game = await StartAsync();
        await PlayAsync(game, game.White, "e2", "e4");
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        game.Time.Advance(TimeSpan.FromSeconds(20));

        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);

        MatchFoundPayload found = await ReadAsync<MatchFoundPayload>(game.Black, MessageTypes.MatchFound);
        Assert.True(found.Resumed);
        Assert.Equal(game.MatchId, found.MatchId);
        Assert.Equal(MatchColors.Black, found.Color);
        Assert.Equal("White", found.OpponentName);
        MatchStatePayload state = await ReadAsync<MatchStatePayload>(game.Black, MessageTypes.MatchState);
        Assert.Equal("e4", Assert.Single(state.Moves).To);
        Assert.Null(state.DisconnectMsLeft);

        // Black's clock ran while they were away (their 10 s of grace first).
        Assert.Equal(0, state.Clocks.Black.GraceMsLeft);
        Assert.Equal(290_000, state.Clocks.Black.MsLeft);

        OpponentReconnectedPayload back =
            await ReadAsync<OpponentReconnectedPayload>(game.White, MessageTypes.OpponentReconnected);
        Assert.Equal(game.MatchId, back.MatchId);

        // The timer has stopped, and the game goes on.
        game.Time.Advance(Limit);
        await game.White.AssertAnswersPingAsync();
        await PlayAsync(game, game.Black, "e7", "e5");
    }

    [Fact]
    public async Task EachDisconnection_HasAFreshTimer()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        game.Time.Advance(TimeSpan.FromSeconds(50));
        await ReturnAsync(game, black: true);

        await DisconnectAsync(game.Black);

        OpponentDisconnectedPayload again =
            await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        Assert.Equal(60_000, again.MsLeft);
        game.Time.Advance(Limit - OneMs);
        await game.White.AssertAnswersPingAsync();
        game.Time.Advance(OneMs);
        await AssertGameOverAsync(game.White, GameResults.White, GameOverReasons.Abandonment);
    }

    [Fact]
    public async Task ThePlayerWhoStays_CanMoveAndTheOfflinePlayersClockRuns()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);

        await MoveAsync(game.White, game.MatchId, "e2", "e4");
        MoveAppliedPayload applied = await ReadAsync<MoveAppliedPayload>(game.White, MessageTypes.MoveApplied);
        Assert.Equal(1, applied.Ply);
        game.Time.Advance(TimeSpan.FromSeconds(15));

        // The state shows Black's timer and clock both going down.
        await game.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.RequestState, "st", new RequestStatePayload { MatchId = game.MatchId }));
        MatchStatePayload state = await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);
        Assert.NotNull(state.DisconnectMsLeft);
        Assert.Null(state.DisconnectMsLeft!.White);
        Assert.Equal(45_000, state.DisconnectMsLeft.Black);
        Assert.Equal(0, state.Clocks.Black.GraceMsLeft);
        Assert.Equal(295_000, state.Clocks.Black.MsLeft);
    }

    [Fact]
    public async Task ThePlayerWhoStays_CanResign()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);

        await game.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, "r", new MatchActionPayload { MatchId = game.MatchId }));

        await AssertGameOverAsync(game.White, GameResults.Black, GameOverReasons.Resignation);
        Assert.Equal(0, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task TheOfflinePlayersClockRunningOutFirst_EndsTheGameOnTime()
    {
        // White to move has 30 s plus 10 s of grace, less than the 60 s to return.
        await using Game game = await StartAsync(initialSeconds: "30");

        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        game.Time.Advance(TimeSpan.FromSeconds(40));

        await AssertGameOverAsync(game.Black, GameResults.Black, GameOverReasons.Timeout);
        Assert.Equal(0, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task ThePresentPlayersClockRunningOut_LosesEvenWithTheOpponentOffline()
    {
        await using Game game = await StartAsync(initialSeconds: "30");

        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        game.Time.Advance(TimeSpan.FromSeconds(40));

        await AssertGameOverAsync(game.White, GameResults.Black, GameOverReasons.Timeout);
    }

    [Theory]
    // White's clock (55 s + 10 s grace) runs out after the 60 s: the abandonment came first.
    [InlineData("55", GameOverReasons.Abandonment)]
    // White's clock (40 s + 10 s grace) runs out before the 60 s: the timeout came first.
    [InlineData("40", GameOverReasons.Timeout)]
    public async Task ALateTimer_StillJudgesWhatHappenedFirst(string initialSeconds, string reason)
    {
        await using Game game = await StartAsync(initialSeconds: initialSeconds);
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);

        // Both moments have passed, but no timer has fired yet. The next message decides.
        game.Time.AdvanceWithoutTimers(TimeSpan.FromSeconds(70));
        await game.Black.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.RequestState, "st", new RequestStatePayload { MatchId = game.MatchId }));

        await AssertGameOverAsync(game.Black, GameResults.Black, reason);
        await AssertErrorAsync(game.Black, "st", ErrorCodes.NoMatch);
    }

    [Fact]
    public async Task AMoveAfterALateTimer_IsNotPlayedAndTheGameEnds()
    {
        await using Game game = await StartAsync();
        await PlayAsync(game, game.White, "e2", "e4");
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);

        game.Time.AdvanceWithoutTimers(Limit + TimeSpan.FromSeconds(1));
        await MoveAsync(game.Black, game.MatchId, "e7", "e5");

        // No "move_applied": the game was over before the move arrived.
        await AssertGameOverAsync(game.Black, GameResults.Black, GameOverReasons.Abandonment);
        await game.Black.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task ServerShutdownWithAPlayerOffline_DropsTheMatchSilently()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);

        Task stopping = game.Server.StopAsync();

        // The close comes first, never "game_over".
        Assert.Equal(WebSocketCloseStatus.EndpointUnavailable, await game.Black.ReceiveCloseAsync());
        await stopping.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task ReturningAfterTheTimerRanOut_FindsNoMatch()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        game.Time.Advance(Limit);
        await AssertGameOverAsync(game.Black, GameResults.Black, GameOverReasons.Abandonment);

        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);

        // Only the result they missed: the player is free to search.
        GameOverPayload missed = await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver);
        Assert.True(missed.Missed);
        Assert.Equal(game.MatchId, missed.MatchId);
        Assert.Equal(GameResults.Black, missed.Result);
        Assert.Equal(GameOverReasons.Abandonment, missed.Reason);
        await game.White.AssertAnswersPingAsync();
        await game.White.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin, "q"));
        QueueStatusPayload status = await ReadAsync<QueueStatusPayload>(game.White, MessageTypes.QueueStatus);
        Assert.True(status.Searching);
    }

    [Fact]
    public async Task AReturningPlayer_CannotJoinTheQueue()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        await ReturnAsync(game, black: false);

        await game.White.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin, "q"));

        await AssertErrorAsync(game.White, "q", ErrorCodes.AlreadyInMatch);
    }

    [Fact]
    public async Task AReplacedLogin_HandsTheSeatOverSilently()
    {
        await using Game game = await StartAsync();
        await PlayAsync(game, game.White, "e2", "e4");
        ClientWebSocket old = game.Black;

        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);

        Assert.Equal((WebSocketCloseStatus)SocketCloseCodes.Replaced, await old.ReceiveCloseAsync());
        old.Dispose();
        MatchFoundPayload found = await ReadAsync<MatchFoundPayload>(game.Black, MessageTypes.MatchFound);
        Assert.True(found.Resumed);
        MatchStatePayload state = await ReadAsync<MatchStatePayload>(game.Black, MessageTypes.MatchState);
        Assert.Single(state.Moves);

        // White hears nothing, no timer runs, and the new connection plays.
        await game.White.AssertAnswersPingAsync();
        game.Time.Advance(Limit);
        await PlayAsync(game, game.Black, "e7", "e5");
    }

    [Fact]
    public async Task AReplacedLoginWhileOffline_IsAnOrdinaryReturn()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);

        // Two logins in a row: the second replaces the first, which has already been sent the match.
        ClientWebSocket first = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);
        await ReadAsync<MatchFoundPayload>(first, MessageTypes.MatchFound);
        await ReadAsync<MatchStatePayload>(first, MessageTypes.MatchState);
        await ReadAsync<OpponentReconnectedPayload>(game.Black, MessageTypes.OpponentReconnected);
        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);
        Assert.Equal((WebSocketCloseStatus)SocketCloseCodes.Replaced, await first.ReceiveCloseAsync());
        first.Dispose();

        Assert.True((await ReadAsync<MatchFoundPayload>(game.White, MessageTypes.MatchFound)).Resumed);
        await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);

        // Black was told once that White is back, and nothing since.
        await game.Black.AssertAnswersPingAsync();
        await PlayAsync(game, game.White, "e2", "e4");
    }

    [Fact]
    public async Task TheOldConnectionOfAReplacedLogin_CanNoLongerPlay()
    {
        await using Game game = await StartAsync();
        ClientWebSocket old = game.White;
        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);
        await ReadAsync<MatchFoundPayload>(game.White, MessageTypes.MatchFound);
        await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);

        // The old connection is closing, so the server drops what it sends before it reaches the match.
        await MoveAsync(old, game.MatchId, "e2", "e4");
        Assert.Equal((WebSocketCloseStatus)SocketCloseCodes.Replaced, await old.ReceiveCloseAsync());
        old.Dispose();

        await game.Black.AssertAnswersPingAsync();
        await PlayAsync(game, game.White, "d2", "d4");
    }

    [Fact]
    public async Task AReturningPlayer_ReconnectsWhileTheOpponentHasTheOfferPending()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        await game.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.DrawOffer, "d", new MatchActionPayload { MatchId = game.MatchId }));
        await ReadAsync<DrawOfferedPayload>(game.White, MessageTypes.DrawOffered);

        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);
        await ReadAsync<MatchFoundPayload>(game.Black, MessageTypes.MatchFound);
        MatchStatePayload state = await ReadAsync<MatchStatePayload>(game.Black, MessageTypes.MatchState);

        Assert.Equal(MatchColors.White, state.DrawOfferBy);
    }

    // ---- Both players offline ----

    private static readonly TimeSpan BothLimit = Matchmaker.BothOfflineLimit;

    [Fact]
    public async Task BothPlayersOffline_IsADrawAfter30Seconds()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        game.Time.Advance(TimeSpan.FromSeconds(50));

        await DisconnectBothAsync(game, game.Black);

        // White had 10 s of their 60 s left, but that timer is paused too.
        game.Time.Advance(BothLimit - OneMs);
        Assert.Equal(1, game.Server.Matchmaker.ActiveMatchCount);
        Assert.Empty(game.Results);

        game.Time.Advance(OneMs);
        GameOverPayload over = Assert.Single(game.Results);
        Assert.Equal(GameResults.Draw, over.Result);
        Assert.Equal(GameOverReasons.BothDisconnected, over.Reason);
        Assert.Equal(0, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task BothPlayersDisconnectingAtTheSameTime_IsADrawAfter30Seconds()
    {
        await using Game game = await StartAsync();

        game.White.Abort();
        game.Black.Abort();
        await WaitForNoConnectionsAsync(game);

        game.Time.Advance(BothLimit - OneMs);
        Assert.Empty(game.Results);
        game.Time.Advance(OneMs);
        Assert.Equal(GameOverReasons.BothDisconnected, Assert.Single(game.Results).Reason);
    }

    [Fact]
    public async Task WhileBothAreOffline_TheClocksStop()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);

        // White, to move, uses their 10 s of grace and 5 s of main time.
        game.Time.Advance(TimeSpan.FromSeconds(15));
        await DisconnectBothAsync(game, game.Black);
        game.Time.Advance(TimeSpan.FromSeconds(25));

        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);
        await ReadAsync<MatchFoundPayload>(game.White, MessageTypes.MatchFound);
        MatchStatePayload state = await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);
        Assert.Equal(295_000, state.Clocks.White.MsLeft);
        Assert.Equal(0, state.Clocks.White.GraceMsLeft);
        Assert.Equal(300_000, state.Clocks.Black.MsLeft);
        Assert.Equal(10_000, state.Clocks.Black.GraceMsLeft);

        // Black's timer had not run at all: it starts now, from 60 s.
        Assert.Equal(60_000, state.DisconnectMsLeft!.Black);
        OpponentDisconnectedPayload black =
            await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        Assert.Equal(60_000, black.MsLeft);

        // White's clock runs again.
        game.Time.Advance(TimeSpan.FromSeconds(5));
        await game.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.RequestState, "st", new RequestStatePayload { MatchId = game.MatchId }));
        state = await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);
        Assert.Equal(290_000, state.Clocks.White.MsLeft);
        Assert.Equal(55_000, state.DisconnectMsLeft!.Black);
    }

    [Fact]
    public async Task AfterOneReturns_TheOtherTimerContinuesFromWhatWasLeft()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        game.Time.Advance(TimeSpan.FromSeconds(20));
        await DisconnectBothAsync(game, game.White);
        game.Time.Advance(TimeSpan.FromSeconds(10));

        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);
        await ReadAsync<MatchFoundPayload>(game.White, MessageTypes.MatchFound);
        await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);

        // Black used 20 of their 60 s before both were offline.
        OpponentDisconnectedPayload black =
            await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        Assert.Equal(40_000, black.MsLeft);

        // The draw timer has stopped, and Black loses when their 40 s run out.
        game.Time.Advance(TimeSpan.FromSeconds(40) - OneMs);
        await game.White.AssertAnswersPingAsync();
        game.Time.Advance(OneMs);
        await AssertGameOverAsync(game.White, GameResults.White, GameOverReasons.Abandonment);
    }

    [Fact]
    public async Task BothOfflineAgain_StartsAFresh30Seconds()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        await DisconnectBothAsync(game, game.White);
        game.Time.Advance(TimeSpan.FromSeconds(20));

        await ReturnWhileOpponentOfflineAsync(game);
        game.Time.Advance(TimeSpan.FromSeconds(5));
        await DisconnectBothAsync(game, game.White);

        game.Time.Advance(BothLimit - OneMs);
        Assert.Empty(game.Results);
        game.Time.Advance(OneMs);
        Assert.Equal(GameOverReasons.BothDisconnected, Assert.Single(game.Results).Reason);
    }

    [Fact]
    public async Task TheSecondDisconnectionNoticedAfterTheFirstTimerRanOut_IsAnAbandonment()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);

        // Black's 60 s run out, but the timer is late; then White's connection ends.
        game.Time.AdvanceWithoutTimers(Limit + TimeSpan.FromSeconds(1));
        await DisconnectBothAsync(game, game.White);

        GameOverPayload over = Assert.Single(game.Results);
        Assert.Equal(GameResults.White, over.Result);
        Assert.Equal(GameOverReasons.Abandonment, over.Reason);
        Assert.Equal(0, game.Server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task TheSecondDisconnectionNoticedAfterAFlagFell_IsATimeout()
    {
        // White, to move, has 30 s plus 10 s of grace.
        await using Game game = await StartAsync(initialSeconds: "30");
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);

        game.Time.AdvanceWithoutTimers(TimeSpan.FromSeconds(45));
        await DisconnectBothAsync(game, game.White);

        GameOverPayload over = Assert.Single(game.Results);
        Assert.Equal(GameResults.Black, over.Result);
        Assert.Equal(GameOverReasons.Timeout, over.Reason);
    }

    [Fact]
    public async Task ReturningAfterALateDrawTimer_FindsTheGameDrawn()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        await DisconnectBothAsync(game, game.White);

        // The 30 s have passed, but the timer is late: the login decides first.
        game.Time.AdvanceWithoutTimers(BothLimit + TimeSpan.FromSeconds(1));
        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);

        // The game ends during the login, so the result comes as a missed one.
        GameOverPayload missed = await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver);
        Assert.True(missed.Missed);
        Assert.Equal(GameOverReasons.BothDisconnected, missed.Reason);
        await game.White.AssertAnswersPingAsync();
        GameOverPayload over = Assert.Single(game.Results);
        Assert.Equal(GameOverReasons.BothDisconnected, over.Reason);
        AssertClockAt(over.Clocks.White, 300_000, 10_000);
        Assert.Equal(0, game.Server.Matchmaker.ActiveMatchCount);
    }

    // ---- Results missed while offline ----

    [Fact]
    public async Task AMissedResult_IsSentOnceAfterLogin()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        game.Time.Advance(Limit);
        await AssertGameOverAsync(game.Black, GameResults.Black, GameOverReasons.Abandonment);

        using (ClientWebSocket first = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken))
        {
            Assert.True((await ReadAsync<GameOverPayload>(first, MessageTypes.GameOver)).Missed);
            await first.SendTextAsync(ProtocolCodec.Encode(MessageTypes.Ping, "p"));
            await ReadAsync<object>(first, MessageTypes.Pong);
            using var timeout = TestClient.Timeout();
            await first.CloseAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
        }

        // The next login gets nothing.
        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);
        await game.White.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task ALoggedOutPlayer_GetsTheResultAfterLoggingInAgain()
    {
        await using Game game = await StartAsync();
        await game.Server.LogOutAsync(game.WhiteToken);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        await game.Black.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, "r", new MatchActionPayload { MatchId = game.MatchId }));
        await AssertGameOverAsync(game.Black, GameResults.White, GameOverReasons.Resignation);

        // A new login, since the old session has ended.
        using ClientWebSocket white = await game.Server.ConnectAuthenticatedAsync(
            await game.Server.CreateSessionAsync("White"));

        GameOverPayload missed = await ReadAsync<GameOverPayload>(white, MessageTypes.GameOver);
        Assert.True(missed.Missed);
        Assert.Equal(GameResults.White, missed.Result);
    }

    [Fact]
    public async Task ADrawWhileBothWereOffline_IsSentToBothWhenTheyReturn()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        await DisconnectBothAsync(game, game.Black);
        game.Time.Advance(BothLimit);

        foreach (string token in new[] { game.WhiteToken, game.BlackToken })
        {
            using ClientWebSocket player = await game.Server.ConnectAuthenticatedAsync(token);
            GameOverPayload missed = await ReadAsync<GameOverPayload>(player, MessageTypes.GameOver);
            Assert.True(missed.Missed);
            Assert.Equal(GameResults.Draw, missed.Result);
            Assert.Equal(GameOverReasons.BothDisconnected, missed.Reason);
        }
    }

    [Fact]
    public async Task ATimeoutWhileOffline_IsSentAfterLogin()
    {
        await using Game game = await StartAsync(initialSeconds: "30");
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        game.Time.Advance(TimeSpan.FromSeconds(40));
        await AssertGameOverAsync(game.Black, GameResults.Black, GameOverReasons.Timeout);

        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);

        GameOverPayload missed = await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver);
        Assert.True(missed.Missed);
        Assert.Equal(GameOverReasons.Timeout, missed.Reason);
        Assert.Equal(0, missed.Clocks.White.MsLeft);
    }

    [Fact]
    public async Task AResignationWhileOffline_IsSentAfterLogin()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        await game.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, "r", new MatchActionPayload { MatchId = game.MatchId }));
        await AssertGameOverAsync(game.White, GameResults.Black, GameOverReasons.Resignation);

        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);

        GameOverPayload missed = await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver);
        Assert.True(missed.Missed);
        Assert.Equal(GameResults.Black, missed.Result);
        Assert.Equal(GameOverReasons.Resignation, missed.Reason);
    }

    [Fact]
    public async Task ACheckmateWhileOffline_IsSentAfterLogin()
    {
        // White mates with Rh8.
        await using Game game = await StartAsync(startFen: "k7/8/1K6/8/8/8/8/7R w - - 0 1");
        await DisconnectAsync(game.Black);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
        await MoveAsync(game.White, game.MatchId, "h1", "h8");
        await ReadAsync<MoveAppliedPayload>(game.White, MessageTypes.MoveApplied);
        await AssertGameOverAsync(game.White, GameResults.White, GameOverReasons.Checkmate);

        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);

        GameOverPayload missed = await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver);
        Assert.True(missed.Missed);
        Assert.Equal(GameOverReasons.Checkmate, missed.Reason);
    }

    [Fact]
    public async Task AReconnectingClientAskingForItsMatch_GetsTheResultAndThenNoMatch()
    {
        await using Game game = await StartAsync();
        await DisconnectAsync(game.White);
        await ReadAsync<OpponentDisconnectedPayload>(game.Black, MessageTypes.OpponentDisconnected);
        game.Time.Advance(Limit);

        // The client sends its request right after "auth_ok", without waiting for anything else.
        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);
        await game.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.RequestState, "st", new RequestStatePayload { MatchId = game.MatchId }));

        Assert.True((await ReadAsync<GameOverPayload>(game.White, MessageTypes.GameOver)).Missed);
        await AssertErrorAsync(game.White, "st", ErrorCodes.NoMatch);
    }

    // ---- Results sent to a connection that may have been broken ----

    [Fact]
    public async Task ALoginThatReplacesAConnection_GetsTheRecentResultAgain()
    {
        await using Game game = await StartAsync();
        await game.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, "r", new MatchActionPayload { MatchId = game.MatchId }));
        await AssertGameOverAsync(game.White, GameResults.Black, GameOverReasons.Resignation);

        // Black's connection got the result, but Black's game reconnects as if it never arrived.
        game.Time.Advance(RecentLimit - OneMs);
        ClientWebSocket old = game.Black;
        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);

        GameOverPayload again = await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver);
        Assert.True(again.Missed);
        Assert.Equal(game.MatchId, again.MatchId);
        Assert.Equal(GameOverReasons.Resignation, again.Reason);
        old.Dispose();

        // Only once.
        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);
        await game.Black.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task ALoginAfterABrokenConnection_GetsTheRecentResultAgain()
    {
        await using Game game = await StartAsync();
        await game.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, "r", new MatchActionPayload { MatchId = game.MatchId }));
        await AssertGameOverAsync(game.White, GameResults.Black, GameOverReasons.Resignation);

        // The server notices Black's broken connection before Black logs in again.
        game.Black.Abort();
        await WaitForConnectionsAsync(game, 1);
        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);

        Assert.True((await ReadAsync<GameOverPayload>(game.Black, MessageTypes.GameOver)).Missed);
    }

    [Fact]
    public async Task ALoginAfterAProperClose_DoesNotGetTheResultAgain()
    {
        await using Game game = await StartAsync();
        await game.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, "r", new MatchActionPayload { MatchId = game.MatchId }));
        await AssertGameOverAsync(game.White, GameResults.Black, GameOverReasons.Resignation);

        // Black has the result before closing; otherwise the server keeps it as missed.
        await AssertGameOverAsync(game.Black, GameResults.Black, GameOverReasons.Resignation);
        using (var timeout = TestClient.Timeout())
        {
            await game.Black.CloseAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
        }

        await WaitForConnectionsAsync(game, 1);
        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);

        await game.Black.AssertAnswersPingAsync();
    }

    [Fact]
    public async Task ALoginThatReplacesAConnectionTooLate_DoesNotGetTheResultAgain()
    {
        await using Game game = await StartAsync();
        await game.White.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Resign, "r", new MatchActionPayload { MatchId = game.MatchId }));
        await AssertGameOverAsync(game.White, GameResults.Black, GameOverReasons.Resignation);

        game.Time.Advance(RecentLimit);
        ClientWebSocket old = game.Black;
        game.Black = await game.Server.ConnectAuthenticatedAsync(game.BlackToken);

        await game.Black.AssertAnswersPingAsync();
        old.Dispose();
    }

    private static readonly TimeSpan RecentLimit = Matchmaker.RecentResultLimit;

    // Each connection reports its end once, after the matchmaker has handled it.
    private static async Task WaitForConnectionsAsync(Game game, int count)
    {
        while (game.Server.Connections.Count > count)
        {
            await game.Server.NextDisconnectAsync();
        }
    }

    private static void AssertClockAt(PlayerClockPayload clock, long msLeft, long graceMsLeft)
    {
        Assert.Equal(msLeft, clock.MsLeft);
        Assert.Equal(graceMsLeft, clock.GraceMsLeft);
    }

    // Ends the second player's connection while the first is already offline, and waits for the server.
    private static async Task DisconnectBothAsync(Game game, ClientWebSocket second)
    {
        await DisconnectAsync(second);
        await WaitForNoConnectionsAsync(game);
    }

    // Each connection reports its end once, after the matchmaker has handled it.
    private static async Task WaitForNoConnectionsAsync(Game game)
    {
        while (game.Server.Connections.Count > 0)
        {
            await game.Server.NextDisconnectAsync();
        }
    }

    // White logs in again while Black is offline, and reads what the server sends.
    private static async Task ReturnWhileOpponentOfflineAsync(Game game)
    {
        game.White = await game.Server.ConnectAuthenticatedAsync(game.WhiteToken);
        await ReadAsync<MatchFoundPayload>(game.White, MessageTypes.MatchFound);
        await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);
        await ReadAsync<OpponentDisconnectedPayload>(game.White, MessageTypes.OpponentDisconnected);
    }

    private static async Task<Game> StartAsync(string? initialSeconds = null, string? startFen = null)
    {
        var time = new FakeTime();
        RunningServer server = await RunningServer.StartAsync(configureServices: services =>
        {
            services.AddSingleton<IMatchRandom>(new FirstIsWhite());
            services.AddSingleton<TimeProvider>(time);
            // Added last, so it replaces the server's own settings.
            services.AddSingleton(MatchSettings.Create(startFen, isDevelopment: true, initialSeconds));
        });
        var game = new Game(
            server, time, await server.CreateSessionAsync("White"), await server.CreateSessionAsync("Black"));
        server.Matchmaker.ResultDecided += game.Results.Enqueue;
        game.White = await server.ConnectAuthenticatedAsync(game.WhiteToken);
        game.Black = await server.ConnectAuthenticatedAsync(game.BlackToken);

        await game.White.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin, "w"));
        await ReadAsync<QueueStatusPayload>(game.White, MessageTypes.QueueStatus);
        await game.Black.SendTextAsync(ProtocolCodec.Encode(MessageTypes.QueueJoin, "b"));
        await ReadAsync<QueueStatusPayload>(game.Black, MessageTypes.QueueStatus);

        MatchFoundPayload found = await ReadAsync<MatchFoundPayload>(game.White, MessageTypes.MatchFound);
        Assert.False(found.Resumed);
        await ReadAsync<MatchFoundPayload>(game.Black, MessageTypes.MatchFound);
        await ReadAsync<MatchStatePayload>(game.White, MessageTypes.MatchState);
        await ReadAsync<MatchStatePayload>(game.Black, MessageTypes.MatchState);
        game.MatchId = found.MatchId;
        return game;
    }

    // Like a killed process: the connection breaks without a close.
    private static Task DisconnectAsync(ClientWebSocket player)
    {
        player.Abort();
        return Task.CompletedTask;
    }

    // Logs the player in again and reads what the server sends both players about it.
    private static async Task ReturnAsync(Game game, bool black)
    {
        ClientWebSocket player = await game.Server.ConnectAuthenticatedAsync(black ? game.BlackToken : game.WhiteToken);
        if (black) game.Black = player;
        else game.White = player;

        await ReadAsync<MatchFoundPayload>(player, MessageTypes.MatchFound);
        await ReadAsync<MatchStatePayload>(player, MessageTypes.MatchState);
        await ReadAsync<OpponentReconnectedPayload>(
            black ? game.White : game.Black, MessageTypes.OpponentReconnected);
    }

    private static Task MoveAsync(ClientWebSocket player, string matchId, string from, string to) =>
        player.SendTextAsync(ProtocolCodec.Encode(
            MessageTypes.Move, "mv", new MovePayload { MatchId = matchId, From = from, To = to }));

    // Plays a move that must be accepted, and reads "move_applied" on both sides.
    private static async Task PlayAsync(Game game, ClientWebSocket player, string from, string to)
    {
        await MoveAsync(player, game.MatchId, from, to);
        await ReadAsync<MoveAppliedPayload>(game.White, MessageTypes.MoveApplied);
        await ReadAsync<MoveAppliedPayload>(game.Black, MessageTypes.MoveApplied);
    }

    private static async Task AssertGameOverAsync(ClientWebSocket player, string result, string reason)
    {
        GameOverPayload over = await ReadAsync<GameOverPayload>(player, MessageTypes.GameOver);
        Assert.Equal(result, over.Result);
        Assert.Equal(reason, over.Reason);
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
