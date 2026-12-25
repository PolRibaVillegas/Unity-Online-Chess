using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Networking;
using ChessClient.Net;

namespace Chess.Server.Tests;

/// <summary>The client's matchmaking logic: first alone with a fake sender, then against the real server.</summary>
public class MatchmakingClientTests
{
    // ---- Alone: the replies are made up by the test. ----

    private sealed class Harness
    {
        private int _lastId;

        public Harness(bool connected = true)
        {
            Router = new MessageRouter(Problems.Add);
            Client = new MatchmakingClient(Router, Send, Problems.Add);
            Client.MatchFound += Found.Add;
            Client.MatchEnded += Ended.Add;
            Client.MissedResult += Missed.Add;
            Client.EloChanged += Elos.Add;
            if (connected) Client.OnConnectionStateChanged(ConnectionState.Connected);
        }

        public MessageRouter Router { get; }

        public MatchmakingClient Client { get; }

        public List<string> Problems { get; } = new();

        public List<(string Type, string Id, object Payload)> Sent { get; } = new();

        public List<MatchInfo> Found { get; } = new();

        public List<MatchEndCause> Ended { get; } = new();

        public List<GameOverPayload> Missed { get; } = new();

        public List<int> Elos { get; } = new();

        public string LastId => Sent[Sent.Count - 1].Id;

        public void Receive(string type, string? id, object payload)
        {
            string json = ProtocolCodec.Encode(type, id, payload);
            Assert.True(ProtocolCodec.TryDecode(json, out MessageEnvelope envelope, out string error), error);
            Router.Dispatch(envelope);
        }

        public void Status(string id, bool searching) =>
            Receive(MessageTypes.QueueStatus, id, new QueueStatusPayload { Searching = searching });

        public void MatchFound(string matchId = "m1", string color = MatchColors.White, bool resumed = false) =>
            Receive(MessageTypes.MatchFound, null, new MatchFoundPayload
            {
                MatchId = matchId,
                Color = color,
                OpponentName = "Opponent",
                OpponentElo = 1337,
                TimeControl = new TimeControlPayload { InitialSeconds = 300, IncrementSeconds = 0, FirstMoveGraceSeconds = 10 },
                Resumed = resumed
            });

        public void GameOver(
            string matchId = "m1", bool missed = false, string color = MatchColors.White, bool rated = true) =>
            Receive(MessageTypes.GameOver, null, new GameOverPayload
            {
                MatchId = matchId,
                Color = color,
                Elo = !rated ? null : new EloChangesPayload
                {
                    White = new EloChangePayload { Before = 1200, After = 1216 },
                    Black = new EloChangePayload { Before = 1200, After = 1184 }
                },
                Result = GameResults.White,
                Reason = GameOverReasons.Abandonment,
                Clocks = new ClocksPayload
                {
                    White = new PlayerClockPayload { MsLeft = 1000 },
                    Black = new PlayerClockPayload { MsLeft = 1000 }
                },
                Missed = missed
            });

        // The connection breaks and comes back; the client asks for its match.
        public string Reconnect()
        {
            Client.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
            Client.OnConnectionStateChanged(ConnectionState.Connecting);
            Client.OnConnectionStateChanged(ConnectionState.Connected);
            Assert.Equal(MessageTypes.RequestState, Sent[^1].Type);
            return LastId;
        }

        public void Abandoned(string matchId = "m1") =>
            Receive(MessageTypes.MatchAbandoned, null, new MatchAbandonedPayload { MatchId = matchId });

        public void Error(string id, string code) =>
            Receive(MessageTypes.Error, id, new ErrorPayload { Code = code, Message = "text" });

        // Searching, as the server would confirm it.
        public void StartSearching()
        {
            Assert.True(Client.Search());
            Status(LastId, true);
        }

        public void StartMatch()
        {
            MatchFound();
            Assert.Equal(MatchmakingState.InMatch, Client.State);
        }

        private string Send(string type, object payload)
        {
            string id = "r" + ++_lastId;
            Sent.Add((type, id, payload));
            return id;
        }
    }

    [Fact]
    public void NotConnected_NothingCanBeSent()
    {
        var h = new Harness(connected: false);

        Assert.False(h.Client.CanSearch);
        Assert.False(h.Client.Search());
        Assert.Empty(h.Sent);
    }

    [Fact]
    public void Search_WaitsForTheServerBeforeItIsSearching()
    {
        var h = new Harness();

        Assert.True(h.Client.Search());

        Assert.Equal(MessageTypes.QueueJoin, Assert.Single(h.Sent).Type);
        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.False(h.Client.CanSearch);
        Assert.True(h.Client.IsBusy);

        h.Status(h.LastId, true);

        Assert.False(h.Client.IsBusy);
        Assert.Equal(MatchmakingState.Searching, h.Client.State);
        Assert.True(h.Client.CanCancel);
        Assert.False(h.Client.CanSearch);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void WhileARequestIsInFlight_NothingElseIsSent()
    {
        var h = new Harness();
        h.StartSearching();
        Assert.True(h.Client.Cancel());

        Assert.False(h.Client.Cancel());
        Assert.False(h.Client.Search());

        Assert.Equal(2, h.Sent.Count);
    }

    [Fact]
    public void Cancel_GoesIdleWhenTheServerConfirms()
    {
        var h = new Harness();
        h.StartSearching();

        Assert.True(h.Client.Cancel());
        Assert.Equal(MessageTypes.QueueLeave, h.Sent[1].Type);
        Assert.Equal(MatchmakingState.Searching, h.Client.State);

        h.Status(h.LastId, false);

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.True(h.Client.CanSearch);
    }

    [Fact]
    public void MatchFoundWhileCancelling_WinsOverTheLateStatus()
    {
        var h = new Harness();
        h.StartSearching();
        h.Client.Cancel();
        string cancelId = h.LastId;

        h.MatchFound();
        h.Status(cancelId, false);

        Assert.Equal(MatchmakingState.InMatch, h.Client.State);
        Assert.False(h.Client.CanSearch);
        Assert.Single(h.Found);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void QueueStatusOfNoRequest_IsReportedAndIgnored()
    {
        var h = new Harness();
        h.Status("zz", true);
        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.Single(h.Problems);

        // A wrong id does not answer the request that is waiting.
        h.Client.Search();
        h.Status("zz", true);

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.False(h.Client.CanSearch);
        Assert.Equal(2, h.Problems.Count);
    }

    [Fact]
    public void MatchFound_StoresTheMatchAndRaisesTheEvent()
    {
        var h = new Harness();

        h.MatchFound("abc", MatchColors.Black);

        Assert.Equal(MatchmakingState.InMatch, h.Client.State);
        MatchInfo match = h.Client.CurrentMatch;
        Assert.Equal("abc", match.MatchId);
        Assert.False(match.IsWhite);
        Assert.Equal("Opponent", match.OpponentName);
        Assert.Equal(1337, match.OpponentElo);
        Assert.Equal(300, match.InitialSeconds);
        Assert.Equal(0, match.IncrementSeconds);
        Assert.Same(match, Assert.Single(h.Found));
    }

    [Fact]
    public void MatchFoundDuringAMatch_IsReportedAndIgnored()
    {
        var h = new Harness();
        h.StartMatch();

        h.MatchFound("other");

        Assert.Equal("m1", h.Client.CurrentMatch.MatchId);
        Assert.Single(h.Found);
        Assert.Single(h.Problems);
    }

    [Fact]
    public void AGameOverOfTheMatch_GoesIdleWithoutEndingIt()
    {
        var h = new Harness();
        h.StartMatch();

        h.GameOver();

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.Null(h.Client.CurrentMatch);
        Assert.Empty(h.Ended);
        Assert.Empty(h.Missed);
        Assert.False(h.Client.WantsToKeepReconnecting);
        Assert.True(h.Client.CanSearch);
    }

    [Fact]
    public void AlreadyInMatchError_FreesTheRequestAndReportsAProblem()
    {
        var h = new Harness();
        h.Client.Search();

        h.Error(h.LastId, ErrorCodes.AlreadyInMatch);

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.True(h.Client.CanSearch);
        Assert.Single(h.Problems);
    }

    [Fact]
    public void ErrorForAnotherRequest_IsIgnored()
    {
        var h = new Harness();
        h.Client.Search();

        h.Error("echo-1", ErrorCodes.InvalidPayload);

        Assert.False(h.Client.CanSearch);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void ConnectionLostWhileSearching_GoesIdleAndSearchesAgainAfterReconnecting()
    {
        var h = new Harness();
        h.StartSearching();

        h.Client.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.False(h.Client.CanSearch);
        Assert.Empty(h.Ended);

        h.Client.OnConnectionStateChanged(ConnectionState.Connected);

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.True(h.Client.CanSearch);
    }

    [Fact]
    public void ConnectionEndingForGoodInAMatch_EndsItWithConnectionLost()
    {
        var h = new Harness();
        h.StartMatch();

        h.Client.OnConnectionStateChanged(ConnectionState.Disconnected);

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.Null(h.Client.CurrentMatch);
        Assert.Equal(MatchEndCause.ConnectionLost, Assert.Single(h.Ended));
    }

    [Fact]
    public void ConnectionEndingForGoodWhileReconnecting_EndsTheMatch()
    {
        var h = new Harness();
        h.StartMatch();
        h.Client.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);

        h.Client.OnConnectionStateChanged(ConnectionState.Disconnected);

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.Equal(MatchEndCause.ConnectionLost, Assert.Single(h.Ended));
    }

    [Fact]
    public void ConnectionLostInAMatch_KeepsTheMatchWhileReconnecting()
    {
        var h = new Harness();
        h.StartMatch();
        Assert.True(h.Client.WantsToKeepReconnecting);
        Assert.False(h.Client.IsReconnecting);

        h.Client.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);

        Assert.Equal(MatchmakingState.InMatch, h.Client.State);
        Assert.Equal("m1", h.Client.CurrentMatch.MatchId);
        Assert.True(h.Client.IsReconnecting);
        Assert.True(h.Client.WantsToKeepReconnecting);
        Assert.False(h.Client.CanSearch);
        Assert.Empty(h.Ended);
    }

    [Fact]
    public void AfterReconnecting_TheClientAsksForItsMatch_AndTheResumedMatchContinuesIt()
    {
        var h = new Harness();
        h.StartMatch();

        h.Reconnect();

        var request = Assert.IsType<RequestStatePayload>(h.Sent[^1].Payload);
        Assert.Equal("m1", request.MatchId);
        Assert.True(h.Client.IsReconnecting);

        h.MatchFound(resumed: true);

        Assert.False(h.Client.IsReconnecting);
        Assert.Equal(MatchmakingState.InMatch, h.Client.State);
        // The same match goes on: no new pairing for the screens.
        Assert.Single(h.Found);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void NoMatchAfterReconnecting_EndsTheMatchAsNoLongerAvailable()
    {
        var h = new Harness();
        h.StartMatch();
        string requestId = h.Reconnect();

        h.Error(requestId, ErrorCodes.NoMatch);

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.Equal(MatchEndCause.NoLongerAvailable, Assert.Single(h.Ended));
        Assert.False(h.Client.IsReconnecting);
        Assert.True(h.Client.CanSearch);
    }

    [Fact]
    public void AnAbandonedMatchAfterReconnecting_EndsItOnceWithThatCause()
    {
        var h = new Harness();
        h.StartMatch();
        string requestId = h.Reconnect();

        h.Abandoned();
        h.Error(requestId, ErrorCodes.NoMatch);

        Assert.Equal(MatchEndCause.ServerRestarted, Assert.Single(h.Ended));
        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.True(h.Client.CanSearch);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void AnAbandonedMatchThisClientWasNotFollowing_IsReportedToo()
    {
        var h = new Harness();

        h.Abandoned("before");

        Assert.Equal(MatchEndCause.ServerRestarted, Assert.Single(h.Ended));
        Assert.True(h.Client.CanSearch);
    }

    [Fact]
    public void AnAbandonedMatchWhoseResultWasShown_IsIgnored()
    {
        var h = new Harness();
        h.StartMatch();
        h.GameOver(rated: false);

        h.Abandoned();

        Assert.Empty(h.Ended);
    }

    [Fact]
    public void AnotherAbandonedMatch_DoesNotEndTheCurrentOne()
    {
        var h = new Harness();
        h.StartMatch();

        h.Abandoned("other");

        Assert.Equal(MatchmakingState.InMatch, h.Client.State);
        Assert.Empty(h.Ended);
        Assert.Single(h.Problems);
    }

    [Fact]
    public void AMissedResultBeforeNoMatch_EndsTheGameWithItsResult()
    {
        var h = new Harness();
        h.StartMatch();
        string requestId = h.Reconnect();

        h.GameOver(missed: true);
        h.Error(requestId, ErrorCodes.NoMatch);

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.Empty(h.Ended);
        // It is the match on the screen, so it is not a notice for elsewhere.
        Assert.Empty(h.Missed);
    }

    [Fact]
    public void AnotherErrorForTheRequestAfterReconnecting_KeepsTheMatch()
    {
        var h = new Harness();
        h.StartMatch();
        string requestId = h.Reconnect();

        h.Error(requestId, ErrorCodes.InvalidPayload);

        Assert.Equal(MatchmakingState.InMatch, h.Client.State);
        Assert.Empty(h.Ended);
        Assert.Single(h.Problems);
    }

    [Fact]
    public void NoMatchAfterTheMatchCameBack_IsIgnored()
    {
        var h = new Harness();
        h.StartMatch();
        string requestId = h.Reconnect();
        h.MatchFound(resumed: true);

        h.Error(requestId, ErrorCodes.NoMatch);

        Assert.Equal(MatchmakingState.InMatch, h.Client.State);
        Assert.Empty(h.Ended);
    }

    [Fact]
    public void LeavingAMatchWhileReconnecting_GoesIdleWithoutEndingIt()
    {
        var h = new Harness();
        h.StartMatch();
        Assert.False(h.Client.LeaveMatch());

        h.Client.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        Assert.True(h.Client.LeaveMatch());

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.Null(h.Client.CurrentMatch);
        Assert.False(h.Client.WantsToKeepReconnecting);
        Assert.Empty(h.Ended);

        // The server still had it: it comes back as a new pairing.
        h.Client.OnConnectionStateChanged(ConnectionState.Connected);
        Assert.DoesNotContain(h.Sent, s => s.Type == MessageTypes.RequestState);
        h.MatchFound(resumed: true);
        Assert.Equal(2, h.Found.Count);
        Assert.Equal(MatchmakingState.InMatch, h.Client.State);
    }

    [Fact]
    public void ALeftMatchThatEndedMeanwhile_IsReportedAsMissed()
    {
        var h = new Harness();
        h.StartMatch();
        h.Client.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        h.Client.LeaveMatch();
        h.Client.OnConnectionStateChanged(ConnectionState.Connected);

        h.GameOver(missed: true);

        Assert.Equal("m1", Assert.Single(h.Missed).MatchId);
    }

    [Fact]
    public void AResumedMatchWhenIdle_StartsFollowingIt()
    {
        var h = new Harness();

        h.MatchFound("abc", MatchColors.Black, resumed: true);

        Assert.Equal(MatchmakingState.InMatch, h.Client.State);
        Assert.Equal("abc", Assert.Single(h.Found).MatchId);
        Assert.False(h.Client.IsReconnecting);
    }

    [Fact]
    public void AResumedMatchThatIsNotTheCurrentOne_ReplacesIt()
    {
        var h = new Harness();
        h.StartMatch();
        h.Reconnect();

        h.MatchFound("other", resumed: true);

        Assert.Equal("other", h.Client.CurrentMatch.MatchId);
        Assert.Equal(2, h.Found.Count);
        Assert.False(h.Client.IsReconnecting);
        Assert.Single(h.Problems);
    }

    [Theory]
    [InlineData(MatchColors.White, 1216)]
    [InlineData(MatchColors.Black, 1184)]
    public void ARatedGame_ReportsThePlayersNewElo(string color, int elo)
    {
        var h = new Harness();
        h.StartMatch();

        h.GameOver(color: color);

        Assert.Equal(elo, Assert.Single(h.Elos));
    }

    [Fact]
    public void AMissedRatedGame_ReportsTheNewElo()
    {
        var h = new Harness();

        h.GameOver("old", missed: true, color: MatchColors.Black);

        Assert.Equal(1184, Assert.Single(h.Elos));
    }

    [Fact]
    public void AnUnratedGame_ReportsNoElo()
    {
        var h = new Harness();
        h.StartMatch();

        h.GameOver(rated: false);

        Assert.Empty(h.Elos);
        Assert.Equal(MatchmakingState.Idle, h.Client.State);
    }

    [Fact]
    public void AMissedResultOfAnUnknownMatch_IsReportedOnce()
    {
        var h = new Harness();

        h.GameOver("old", missed: true);
        h.GameOver("old", missed: true);

        Assert.Equal("old", Assert.Single(h.Missed).MatchId);
        Assert.Equal(MatchmakingState.Idle, h.Client.State);
    }

    [Fact]
    public void AResultSentAgainForAFinishedMatch_IsIgnored()
    {
        var h = new Harness();
        h.StartMatch();
        h.GameOver();

        h.Client.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        h.Client.OnConnectionStateChanged(ConnectionState.Connected);
        h.GameOver(missed: true);

        // Idle, so nothing was asked for.
        Assert.DoesNotContain(h.Sent, s => s.Type == MessageTypes.RequestState);
        Assert.Empty(h.Missed);
        Assert.Equal(MatchmakingState.Idle, h.Client.State);
    }

    [Fact]
    public void AGameOverOfAnUnknownMatchThatWasNotMissed_IsIgnored()
    {
        var h = new Harness();

        h.GameOver("other");

        Assert.Empty(h.Missed);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void ConnectionLostWithARequestInFlight_ForgetsTheRequest()
    {
        var h = new Harness();
        h.Client.Search();

        h.Client.OnConnectionStateChanged(ConnectionState.Connecting);
        h.Client.OnConnectionStateChanged(ConnectionState.Connected);

        Assert.True(h.Client.CanSearch);
    }

    [Fact]
    public void MatchFoundWithAnUnknownColor_IsReportedAndIgnored()
    {
        var h = new Harness();

        h.MatchFound(color: "green");

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
        Assert.Empty(h.Found);
        Assert.Single(h.Problems);
        Assert.Equal(MessageTypes.Resign, Assert.Single(h.Sent).Type);
    }

    [Fact]
    public void Dispose_StopsListening()
    {
        var h = new Harness();

        h.Client.Dispose();
        h.MatchFound();

        Assert.Equal(MatchmakingState.Idle, h.Client.State);
    }

    // ---- Against the real server, through the real connection. ----

    [Fact]
    public async Task TwoClients_SearchAndGetPairedWithOppositeColors()
    {
        await using var server = await RunningServer.StartAsync();
        await using var first = await MatchmakingPlayer.StartAsync(server, "First");
        await using var second = await MatchmakingPlayer.StartAsync(server, "Second");
        await first.WaitUntilAsync(() => first.Client.CanSearch, "the first client to connect");
        await second.WaitUntilAsync(() => second.Client.CanSearch, "the second client to connect");

        Assert.True(first.Client.Search());
        await first.WaitUntilAsync(() => first.Client.State == MatchmakingState.Searching, "the first search");
        Assert.True(second.Client.Search());
        await first.WaitUntilAsync(() => first.Client.State == MatchmakingState.InMatch, "the first match");
        await second.WaitUntilAsync(() => second.Client.State == MatchmakingState.InMatch, "the second match");

        MatchInfo forFirst = first.Client.CurrentMatch;
        MatchInfo forSecond = second.Client.CurrentMatch;
        Assert.NotEqual(forFirst.IsWhite, forSecond.IsWhite);
        Assert.Equal(forFirst.MatchId, forSecond.MatchId);
        Assert.Equal("Second", forFirst.OpponentName);
        Assert.Equal("First", forSecond.OpponentName);
        Assert.Equal(300, forFirst.InitialSeconds);
        Assert.Equal(0, server.Queue.Count);
        Assert.Empty(first.Problems);
        Assert.Empty(second.Problems);
    }

    [Fact]
    public async Task Cancel_LeavesNoGhostEntry()
    {
        await using var server = await RunningServer.StartAsync();
        await using var first = await MatchmakingPlayer.StartAsync(server, "First");
        await using var second = await MatchmakingPlayer.StartAsync(server, "Second");
        await first.WaitUntilAsync(() => first.Client.CanSearch, "the first client to connect");
        await second.WaitUntilAsync(() => second.Client.CanSearch, "the second client to connect");
        first.Client.Search();
        await first.WaitUntilAsync(() => first.Client.State == MatchmakingState.Searching, "the first search");
        Assert.Equal(1, server.Queue.Count);

        Assert.True(first.Client.Cancel());
        await first.WaitUntilAsync(() => first.Client.State == MatchmakingState.Idle, "the cancel");
        Assert.Equal(0, server.Queue.Count);

        // A later search finds nobody to pair with.
        second.Client.Search();
        await second.WaitUntilAsync(() => second.Client.State == MatchmakingState.Searching, "the second search");
        await Task.Delay(300);
        first.Pump();
        second.Pump();
        Assert.Equal(MatchmakingState.Searching, second.Client.State);
        Assert.Equal(MatchmakingState.Idle, first.Client.State);
        Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task DisconnectingWhileSearching_LeavesNoGhostEntry()
    {
        await using var server = await RunningServer.StartAsync();
        await using var first = await MatchmakingPlayer.StartAsync(server, "First");
        await using var second = await MatchmakingPlayer.StartAsync(server, "Second");
        await first.WaitUntilAsync(() => first.Client.CanSearch, "the first client to connect");
        await second.WaitUntilAsync(() => second.Client.CanSearch, "the second client to connect");
        first.Client.Search();
        await first.WaitUntilAsync(() => first.Client.State == MatchmakingState.Searching, "the first search");

        await first.StopAsync();
        Assert.Equal(DisconnectReason.ClosedByClient, await server.NextDisconnectAsync());
        Assert.Equal(0, server.Queue.Count);

        second.Client.Search();
        await second.WaitUntilAsync(() => second.Client.State == MatchmakingState.Searching, "the second search");
        await Task.Delay(300);
        second.Pump();
        Assert.Equal(MatchmakingState.Searching, second.Client.State);
        Assert.Equal(1, server.Queue.Count);
        Assert.Equal(0, server.Matchmaker.ActiveMatchCount);
    }

    [Fact]
    public async Task AfterTheServerDropsTheClient_ItReconnectsIdleAndOutsideTheQueue()
    {
        // The client pings once and then stays quiet too long for this server.
        await using var server = await RunningServer.StartAsync(heartbeatTimeout: "00:00:02");
        await using var player = await MatchmakingPlayer.StartAsync(server, "First", new ConnectionSettings
        {
            PingInterval = TimeSpan.FromSeconds(30),
            ReceiveTimeout = TimeSpan.FromSeconds(30),
            FirstReconnectDelay = TimeSpan.FromMilliseconds(100)
        });
        await player.WaitUntilAsync(() => player.Client.CanSearch, "the client to connect");
        player.Client.Search();
        await player.WaitUntilAsync(() => player.Client.State == MatchmakingState.Searching, "the search");

        // Counted while handling events, because one pass can handle the drop and the reconnection together.
        await player.WaitUntilAsync(() => player.Drops >= 1, "the drop");
        Assert.Equal(MatchmakingState.Idle, player.Client.State);

        await player.WaitUntilAsync(() => player.Client.IsConnected, "the reconnection");
        Assert.Equal(MatchmakingState.Idle, player.Client.State);
        Assert.True(player.Client.CanSearch);
        Assert.Equal(0, server.Queue.Count);
    }

    [Fact]
    public async Task OpponentDisconnecting_KeepsTheMatch()
    {
        await using var server = await RunningServer.StartAsync();
        var (first, second) = await PairAsync(server);
        await using var _1 = first;
        await using var _2 = second;

        await first.StopAsync();

        // The server keeps the match for the 60 s the opponent has to return.
        await second.WaitUntilAsync(() => server.Connections.Count == 1, "the server to see the disconnection");
        Assert.Equal(1, server.Matchmaker.ActiveMatchCount);
        Assert.Equal(MatchmakingState.InMatch, second.Client.State);
        Assert.Empty(second.Ended);
    }

    [Fact]
    public async Task ReplacedLogin_LeavesTheQueue_AndTheNewLoginCanSearch()
    {
        await using var server = await RunningServer.StartAsync();
        await using var older = await MatchmakingPlayer.StartAsync(server, "PolR");
        await older.WaitUntilAsync(() => older.Client.CanSearch, "the client to connect");
        older.Client.Search();
        await older.WaitUntilAsync(() => older.Client.State == MatchmakingState.Searching, "the search");

        await using var newer = await MatchmakingPlayer.StartAsync(server, "PolR");
        await newer.WaitUntilAsync(() => newer.Client.CanSearch, "the new login to connect");
        await older.WaitUntilAsync(() => !older.Client.IsConnected, "the old login to be replaced");

        Assert.Equal(MatchmakingState.Idle, older.Client.State);
        Assert.Equal(0, server.Queue.Count);

        newer.Client.Search();
        await newer.WaitUntilAsync(() => newer.Client.State == MatchmakingState.Searching, "the new search");
        Assert.Equal(1, server.Queue.Count);
    }

    /// <summary>Two connected clients that searched and were paired. The caller disposes them.</summary>
    private static async Task<(MatchmakingPlayer First, MatchmakingPlayer Second)> PairAsync(RunningServer server)
    {
        var first = await MatchmakingPlayer.StartAsync(server, "First");
        var second = await MatchmakingPlayer.StartAsync(server, "Second");
        await first.WaitUntilAsync(() => first.Client.CanSearch, "the first client to connect");
        await second.WaitUntilAsync(() => second.Client.CanSearch, "the second client to connect");
        first.Client.Search();
        await first.WaitUntilAsync(() => first.Client.State == MatchmakingState.Searching, "the first search");
        second.Client.Search();
        await first.WaitUntilAsync(() => first.Client.State == MatchmakingState.InMatch, "the first match");
        await second.WaitUntilAsync(() => second.Client.State == MatchmakingState.InMatch, "the second match");
        return (first, second);
    }

    /// <summary>
    /// A client as the game builds it: the real connection, a router and a MatchmakingClient. The events of
    /// the connection are handled the way NetworkClient does on Unity's main thread, here whenever a test waits.
    /// </summary>
    internal sealed class MatchmakingPlayer : IAsyncDisposable
    {
        private readonly ServerConnection _connection;
        private readonly MessageRouter _router;
        private long _lastRequestId;

        private MatchmakingPlayer(Uri address, string token, ConnectionSettings settings)
        {
            _router = new MessageRouter(Problems.Add);

            // NetworkClient needs no other handler for the login replies either.
            _router.On(MessageTypes.AuthOk, _ => { });
            _router.On(MessageTypes.AuthFailed, _ => { });
            Client = new MatchmakingClient(_router, Send, Problems.Add);
            Game = new OnlineGame(_router, Send, Problems.Add, () => 0);
            Client.MatchFound += Game.Begin;
            Client.MatchEnded += Ended.Add;
            Client.MissedResult += Missed.Add;

            _connection = new ServerConnection(address, settings, token);
            _connection.Start();
        }

        public MatchmakingClient Client { get; }

        public OnlineGame Game { get; }

        public List<string> Problems { get; } = new();

        public List<MatchEndCause> Ended { get; } = new();

        public List<GameOverPayload> Missed { get; } = new();

        /// <summary>The type of every message received, in order.</summary>
        public List<string> Received { get; } = new();

        /// <summary>How many times the connection was lost after being logged in.</summary>
        public int Drops { get; private set; }

        public static async Task<MatchmakingPlayer> StartAsync(
            RunningServer server, string username, ConnectionSettings? settings = null) =>
            new(server.SocketAddress, await server.CreateSessionAsync(username), settings ?? new ConnectionSettings());

        public Task StopAsync() => _connection.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));

        /// <summary>Handles everything the connection has reported so far.</summary>
        public void Pump()
        {
            while (_connection.Events.TryDequeue(out NetworkEvent? next))
            {
                switch (next.Kind)
                {
                    case NetworkEventKind.StateChanged:
                        bool wasConnected = Client.IsConnected;
                        Client.OnConnectionStateChanged(next.State);
                        Game.OnConnectionStateChanged(next.State);
                        if (wasConnected && !Client.IsConnected) Drops++;
                        break;

                    case NetworkEventKind.MessageReceived:
                        Received.Add(next.Message.Type);
                        _router.Dispatch(next.Message);
                        break;
                }

                // What the game's owner does whenever the match state may have changed.
                _connection.KeepReconnecting = Client.WantsToKeepReconnecting;
            }
        }

        public async Task WaitUntilAsync(Func<bool> condition, string description)
        {
            using var timeout = TestClient.Timeout();
            try
            {
                while (true)
                {
                    Pump();
                    if (condition()) return;

                    await Task.Delay(10, timeout.Token);
                }
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException("Gave up waiting for " + description + ".");
            }
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await _connection.StopAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }

        // What NetworkClient.Send does.
        private string? Send(string type, object? payload)
        {
            string id = "r" + ++_lastRequestId;
            return _connection.Send(ProtocolCodec.Encode(type, id, payload)) ? id : null;
        }
    }
}
