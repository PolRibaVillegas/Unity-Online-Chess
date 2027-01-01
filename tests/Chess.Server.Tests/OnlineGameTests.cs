using Chess.Core;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;
using ChessClient.Net;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>The client's online game: first alone with made-up replies, then against the real server.</summary>
public class OnlineGameTests
{
    private const string Start = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    private static Square At(string name)
    {
        Assert.True(Square.TryParse(name, out Square square));
        return square;
    }

    // What the server would send after these moves, such as "e2e4".
    private static string FenAfter(params string[] moves)
    {
        GameState game = GameState.NewGame();
        foreach (string move in moves)
        {
            Assert.True(game.TryApply(new Move(At(move[..2]), At(move[2..]))));
        }

        return game.ToFen();
    }

    private static ClocksPayload Clocks(
        long white = 300_000, long black = 300_000, long whiteGrace = 10_000, long blackGrace = 10_000) => new()
    {
        White = new PlayerClockPayload { MsLeft = white, GraceMsLeft = whiteGrace },
        Black = new PlayerClockPayload { MsLeft = black, GraceMsLeft = blackGrace }
    };

    private sealed class Harness
    {
        private int _lastId;

        public Harness(bool isWhite = true, bool sendState = true)
        {
            Router = new MessageRouter(Problems.Add);
            Game = new OnlineGame(Router, Send, Problems.Add, () => Now);
            Game.MoveRejected += () => Rejections++;
            Game.Begin(new MatchInfo("m1", isWhite, "Opponent", 1337, 300, 0));
            if (sendState) State();
        }

        public MessageRouter Router { get; }

        public OnlineGame Game { get; }

        public double Now { get; set; }

        public int Rejections { get; private set; }

        public List<string> Problems { get; } = new();

        public List<(string Type, string Id, object Payload)> Sent { get; } = new();

        public string LastId => Sent[^1].Id;

        public string LastType => Sent[^1].Type;

        public void Receive(string type, string? id, object payload)
        {
            string json = ProtocolCodec.Encode(type, id, payload);
            Assert.True(ProtocolCodec.TryDecode(json, out MessageEnvelope envelope, out string error), error);
            Router.Dispatch(envelope);
        }

        public void State(
            string[]? moves = null, string? drawOfferBy = null, ClocksPayload? clocks = null,
            DisconnectTimersPayload? away = null, long[]? msLeft = null)
        {
            moves ??= Array.Empty<string>();
            Receive(MessageTypes.MatchState, null, new MatchStatePayload
            {
                MatchId = "m1",
                StartFen = Start,
                Moves = moves.Select((m, i) => new PlayedMovePayload
                {
                    From = m[..2], To = m[2..], MsLeft = msLeft?[i]
                }).ToList(),
                Fen = FenAfter(moves),
                Status = MatchStatuses.Ongoing,
                DrawOfferBy = drawOfferBy,
                Clocks = clocks ?? Clocks(),
                DisconnectMsLeft = away
            });
        }

        public void OpponentAway(long msLeft, string matchId = "m1") =>
            Receive(MessageTypes.OpponentDisconnected, null,
                new OpponentDisconnectedPayload { MatchId = matchId, MsLeft = msLeft });

        public void OpponentBack() =>
            Receive(MessageTypes.OpponentReconnected, null, new OpponentReconnectedPayload { MatchId = "m1" });

        /// <summary>"move_applied" for the last of these moves.</summary>
        public void Applied(string[] moves, ClocksPayload? clocks = null, string? id = null)
        {
            string last = moves[^1];
            Receive(MessageTypes.MoveApplied, id, new MoveAppliedPayload
            {
                MatchId = "m1",
                Ply = moves.Length,
                From = last[..2],
                To = last[2..],
                Fen = FenAfter(moves),
                Clocks = clocks ?? Clocks()
            });
        }

        public void Over(string result, string reason) =>
            Receive(MessageTypes.GameOver, null, new GameOverPayload
            {
                MatchId = "m1", Color = MatchColors.White, Result = result, Reason = reason,
                Clocks = Clocks(white: 1000, whiteGrace: 0)
            });

        public void Offered(string by, string? id = null) =>
            Receive(MessageTypes.DrawOffered, id, new DrawOfferedPayload { MatchId = "m1", By = by });

        public void Declined(string? id = null) =>
            Receive(MessageTypes.DrawDeclined, id, new DrawDeclinedPayload { MatchId = "m1" });

        public void Error(string id, string code) =>
            Receive(MessageTypes.Error, id, new ErrorPayload { Code = code, Message = "text" });

        private string Send(string type, object payload)
        {
            string id = "r" + ++_lastId;
            Sent.Add((type, id, payload));
            return id;
        }
    }

    [Fact]
    public void BeforeTheState_NothingCanBeDone()
    {
        var h = new Harness(sendState: false);

        Assert.Equal(OnlineGamePhase.Starting, h.Game.Phase);
        Assert.False(h.Game.CanMove);
        Assert.False(h.Game.CanResign);
        Assert.Null(h.Game.RunningClock);
        Assert.Equal(300, h.Game.SecondsLeft(PlayerColor.White));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheState_StartsTheGame(bool isWhite)
    {
        var h = new Harness(isWhite);

        Assert.Equal(OnlineGamePhase.Playing, h.Game.Phase);
        Assert.Equal(Start, h.Game.Position.ToFen());
        Assert.Equal(isWhite, h.Game.CanMove);
        Assert.Equal(PlayerColor.White, h.Game.RunningClock);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void AMove_ShowsAtOnceAndIsSent()
    {
        var h = new Harness();

        Assert.True(h.Game.TryMove(At("e2"), At("e4")));

        Assert.Equal(FenAfter("e2e4"), h.Game.Position.ToFen());
        var sent = Assert.IsType<MovePayload>(Assert.Single(h.Sent).Payload);
        Assert.Equal("m1", sent.MatchId);
        Assert.Equal("e2", sent.From);
        Assert.Equal("e4", sent.To);
        Assert.Null(sent.Promotion);
        Assert.True(h.Game.IsMovePending);
        Assert.False(h.Game.CanMove);
        // The clocks switch only when the server confirms.
        Assert.Equal(PlayerColor.White, h.Game.RunningClock);

        h.Applied(new[] { "e2e4" }, id: h.LastId);

        Assert.False(h.Game.IsMovePending);
        Assert.Equal(PlayerColor.Black, h.Game.RunningClock);
        Assert.Single(h.Game.Position.History);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void AnIllegalMove_IsNotSent()
    {
        var h = new Harness();

        Assert.False(h.Game.TryMove(At("e2"), At("e5")));

        Assert.Empty(h.Sent);
        Assert.Equal(Start, h.Game.Position.ToFen());
    }

    [Fact]
    public void TheOpponentsMove_IsApplied()
    {
        var h = new Harness(isWhite: false);

        h.Applied(new[] { "e2e4" });

        Assert.Equal(FenAfter("e2e4"), h.Game.Position.ToFen());
        Assert.True(h.Game.CanMove);
        Assert.Empty(h.Sent);
    }

    [Fact]
    public void ARejectedMove_IsTakenBackAndTheStateRestoresPlay()
    {
        var h = new Harness();
        h.Game.TryMove(At("e2"), At("e4"));

        h.Receive(MessageTypes.MoveRejected, h.LastId,
            new MoveRejectedPayload { MatchId = "m1", Reason = MoveRejectReasons.IllegalMove });

        Assert.Equal(Start, h.Game.Position.ToFen());
        Assert.False(h.Game.CanMove);
        Assert.Equal(1, h.Rejections);

        h.State();
        Assert.True(h.Game.CanMove);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AMessageThatDoesNotFit_AsksForTheState(bool wrongPly)
    {
        var h = new Harness(isWhite: false);

        h.Receive(MessageTypes.MoveApplied, null, new MoveAppliedPayload
        {
            MatchId = "m1",
            Ply = wrongPly ? 3 : 1,
            From = "e2",
            To = "e4",
            Fen = wrongPly ? FenAfter("e2e4") : Start,
            Clocks = Clocks()
        });

        Assert.Equal(MessageTypes.RequestState, h.LastType);
        Assert.Equal(Start, h.Game.Position.ToFen());

        h.State(new[] { "e2e4" });

        Assert.Equal(FenAfter("e2e4"), h.Game.Position.ToFen());
        Assert.True(h.Game.CanMove);
    }

    [Fact]
    public void TheClocks_UseTheGraceFirstAndStopAtZero()
    {
        var h = new Harness();

        h.Now = 4;
        Assert.Equal(6, h.Game.GraceSecondsLeft(PlayerColor.White), 3);
        Assert.Equal(300, h.Game.SecondsLeft(PlayerColor.White), 3);
        Assert.Equal(10, h.Game.GraceSecondsLeft(PlayerColor.Black), 3);

        h.Now = 25;
        Assert.Equal(0, h.Game.GraceSecondsLeft(PlayerColor.White), 3);
        Assert.Equal(285, h.Game.SecondsLeft(PlayerColor.White), 3);
        Assert.Equal(300, h.Game.SecondsLeft(PlayerColor.Black), 3);

        h.Now = 1000;
        Assert.Equal(0, h.Game.SecondsLeft(PlayerColor.White));
        Assert.Equal(OnlineGamePhase.Playing, h.Game.Phase);
    }

    [Fact]
    public void AServerMessage_CorrectsTheClocks()
    {
        var h = new Harness();
        h.Now = 20;

        h.Applied(new[] { "e2e4" }, Clocks(white: 291_000, whiteGrace: 0));
        h.Now = 33;

        Assert.Equal(291, h.Game.SecondsLeft(PlayerColor.White), 3);
        Assert.Equal(297, h.Game.SecondsLeft(PlayerColor.Black), 3);
    }

    [Fact]
    public void GameOver_KeepsTheResultAndStopsEverything()
    {
        var h = new Harness();
        h.Game.TryMove(At("e2"), At("e4"));

        h.Over(GameResults.Black, GameOverReasons.Timeout);
        h.Now = 100;

        Assert.Equal(OnlineGamePhase.Over, h.Game.Phase);
        Assert.Equal(GameResults.Black, h.Game.Result);
        Assert.Equal(GameOverReasons.Timeout, h.Game.Reason);
        // The unconfirmed move was not played.
        Assert.Equal(Start, h.Game.Position.ToFen());
        Assert.Equal(1, h.Game.SecondsLeft(PlayerColor.White), 3);
        Assert.False(h.Game.CanMove);
        Assert.False(h.Game.CanResign);
        Assert.False(h.Game.CanOfferDraw);

        h.Game.Clear();
        Assert.Equal(OnlineGamePhase.None, h.Game.Phase);
        Assert.Null(h.Game.Position);
    }

    [Fact]
    public void AfterTheGame_ItsMovesCanBeReplayed()
    {
        var h = new Harness(sendState: false);
        Assert.Null(h.Game.CreateReplay());

        h.State(new[] { "e2e4", "e7e5" });
        // Not confirmed, so it is not part of the game.
        Assert.True(h.Game.TryMove(At("g1"), At("f3")));
        h.Over(GameResults.Black, GameOverReasons.Timeout);

        MoveLine replay = h.Game.CreateReplay();
        Assert.Equal(new[] { "e4", "e5" }, replay.MainLine.Select(move => move.San));
        Assert.Equal(h.Game.Position.ToFen(), replay.Position.ToFen());

        replay.GoToStart();
        Assert.Equal(Start, replay.Position.ToFen());
        Assert.Equal(2, h.Game.Position.History.Count);
    }

    [Fact]
    public void AfterTheGame_TheReplayHasTheClocksOfEachMove()
    {
        var h = new Harness(isWhite: false);
        h.Applied(new[] { "e2e4" }, Clocks(white: 299_000));
        // After a reconnection, the earlier moves come with their times.
        h.State(new[] { "e2e4", "e7e5" }, msLeft: new[] { 299_000L, 288_000L });
        h.Applied(new[] { "e2e4", "e7e5", "g1f3" }, Clocks(white: 250_000, black: 288_000));
        Assert.Null(h.Game.CreateReplayClocks());

        h.Over(GameResults.Black, GameOverReasons.Resignation); // White has 1 second left, Black 300.

        MoveLine replay = h.Game.CreateReplay();
        ReplayClocks clocks = h.Game.CreateReplayClocks();
        AssertClocks(clocks, replay, 1, 300);
        replay.GoBack();
        AssertClocks(clocks, replay, 299, 288);
        replay.GoBack();
        AssertClocks(clocks, replay, 299, 300);
        replay.GoBack();
        AssertClocks(clocks, replay, 300, 300);

        // Other moves took no time: the clocks stay where the side line starts.
        replay.GoToMainLine(2);
        Assert.True(replay.TryMove(new Move(At("b1"), At("c3"))));
        Assert.True(replay.TryMove(new Move(At("b8"), At("c6"))));
        AssertClocks(clocks, replay, 299, 288);
    }

    [Fact]
    public void WithoutTheTimeOfAMove_TheReplayHasNoClocks()
    {
        var h = new Harness();
        h.State(new[] { "e2e4" });
        h.Over(GameResults.Black, GameOverReasons.Timeout);

        Assert.NotNull(h.Game.CreateReplay());
        Assert.Null(h.Game.CreateReplayClocks());
    }

    [Fact]
    public void ReplayClocks_WhenBlackStarts()
    {
        var clocks = new ReplayClocks(PlayerColor.Black, 60, new long[] { 50_000, 40_000, 30_000 }, 5_000, 6_000);

        Assert.Equal((60, 60), (clocks.SecondsLeft(PlayerColor.White, 0), clocks.SecondsLeft(PlayerColor.Black, 0)));
        Assert.Equal((60, 50), (clocks.SecondsLeft(PlayerColor.White, 1), clocks.SecondsLeft(PlayerColor.Black, 1)));
        Assert.Equal((40, 50), (clocks.SecondsLeft(PlayerColor.White, 2), clocks.SecondsLeft(PlayerColor.Black, 2)));
        Assert.Equal((5, 6), (clocks.SecondsLeft(PlayerColor.White, 3), clocks.SecondsLeft(PlayerColor.Black, 3)));
    }

    private static void AssertClocks(ReplayClocks clocks, MoveLine line, double white, double black) =>
        Assert.Equal((white, black),
            (clocks.SecondsLeft(PlayerColor.White, line), clocks.SecondsLeft(PlayerColor.Black, line)));

    [Fact]
    public void Resigning_IsSentOnceAndWaitsForGameOver()
    {
        var h = new Harness(isWhite: false);

        Assert.True(h.Game.Resign());
        Assert.False(h.Game.Resign());

        Assert.Equal(MessageTypes.Resign, Assert.Single(h.Sent).Type);
        Assert.Equal(OnlineGamePhase.Playing, h.Game.Phase);
    }

    [Fact]
    public void AnOffer_NeedsFiveMovesBeforeTheNext()
    {
        var h = new Harness();
        Assert.True(h.Game.OfferDraw());
        Assert.False(h.Game.CanOfferDraw);
        h.Offered(MatchColors.White, h.LastId);
        Assert.True(h.Game.IsDrawOfferedByMe);
        h.Declined();
        Assert.False(h.Game.IsDrawOfferedByMe);
        Assert.False(h.Game.CanOfferDraw);

        string[] white = { "g1f3", "b1c3", "f3g1", "c3b1", "e2e4" };
        string[] black = { "g8f6", "b8c6", "f6g8", "c6b8", "e7e5" };
        var moves = new List<string>();
        for (int turn = 0; turn < 5; turn++)
        {
            Assert.False(h.Game.CanOfferDraw);
            moves.Add(white[turn]);
            h.Applied(moves.ToArray());
            if (turn == 4) break;
            moves.Add(black[turn]);
            h.Applied(moves.ToArray());
        }

        Assert.True(h.Game.CanOfferDraw);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void TheOpponentsOffer_CanBeAnswered()
    {
        var h = new Harness();
        h.Offered(MatchColors.Black);
        Assert.True(h.Game.CanAnswerDraw);

        Assert.True(h.Game.DeclineDraw());
        Assert.Equal(MessageTypes.DrawDecline, h.LastType);
        h.Declined(h.LastId);
        Assert.False(h.Game.CanAnswerDraw);

        h.Offered(MatchColors.Black);
        Assert.True(h.Game.AcceptDraw());
        Assert.Equal(MessageTypes.DrawAccept, h.LastType);
    }

    [Fact]
    public void MyMove_CancelsTheOpponentsOffer()
    {
        var h = new Harness();
        h.Offered(MatchColors.Black);

        h.Game.TryMove(At("e2"), At("e4"));
        Assert.False(h.Game.CanAnswerDraw);
        h.Applied(new[] { "e2e4" });

        Assert.False(h.Game.CanAnswerDraw);
        Assert.True(h.Game.CanOfferDraw);
    }

    [Fact]
    public void AResync_RestoresAPendingOffer()
    {
        var h = new Harness();

        h.State(drawOfferBy: MatchColors.Black);

        Assert.True(h.Game.CanAnswerDraw);
    }

    [Theory]
    [InlineData(ErrorCodes.DrawOfferNotAllowed)]
    [InlineData(ErrorCodes.NoMatch)]
    public void ARefusedDrawOffer_FreesTheRequest(string code)
    {
        var h = new Harness();
        h.Game.OfferDraw();

        h.Error(h.LastId, code);

        Assert.Equal(code == ErrorCodes.NoMatch, h.Game.CanOfferDraw);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void MessagesForAnotherMatch_AreIgnored()
    {
        var h = new Harness();

        h.Receive(MessageTypes.GameOver, null, new GameOverPayload
        {
            MatchId = "old", Color = MatchColors.White, Result = GameResults.Draw,
            Reason = GameOverReasons.Stalemate, Clocks = Clocks()
        });

        Assert.Equal(OnlineGamePhase.Playing, h.Game.Phase);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void LosingTheConnection_TakesBackTheUnconfirmedMove_AndWaitsForTheMatch()
    {
        var h = new Harness();
        Assert.True(h.Game.TryMove(At("e2"), At("e4")));

        h.Game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);

        Assert.True(h.Game.IsReconnecting);
        Assert.False(h.Game.IsMovePending);
        Assert.Equal(Start, h.Game.Position.ToFen());
        Assert.False(h.Game.CanMove);
        Assert.False(h.Game.CanResign);
        Assert.False(h.Game.CanOfferDraw);
        Assert.Equal(OnlineGamePhase.Playing, h.Game.Phase);

        // Back, but the match has not been sent again yet.
        h.Game.OnConnectionStateChanged(ConnectionState.Connected);
        Assert.True(h.Game.IsReconnecting);
        Assert.False(h.Game.CanMove);

        // The server had played the move before the connection broke.
        h.State(new[] { "e2e4" });

        Assert.False(h.Game.IsReconnecting);
        Assert.Equal(FenAfter("e2e4"), h.Game.Position.ToFen());
        Assert.True(h.Game.CanResign);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void WhileReconnecting_TheOpponentsOfferCannotBeAnswered()
    {
        var h = new Harness();
        h.Offered(MatchColors.Black);
        Assert.True(h.Game.CanAnswerDraw);

        h.Game.OnConnectionStateChanged(ConnectionState.Connecting);

        Assert.False(h.Game.CanAnswerDraw);
        Assert.False(h.Game.AcceptDraw());
    }

    [Fact]
    public void WhileReconnecting_TheClocksKeepCountingDown()
    {
        var h = new Harness();
        h.Now = 100;
        h.State(clocks: Clocks(whiteGrace: 0));

        h.Game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        h.Now = 110;

        Assert.Equal(290, h.Game.SecondsLeft(PlayerColor.White), 3);
        Assert.Equal(PlayerColor.White, h.Game.RunningClock);
    }

    [Fact]
    public void AFinishedGame_IgnoresALostConnection()
    {
        var h = new Harness();
        h.Over(GameResults.Draw, GameOverReasons.Stalemate);

        h.Game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);

        Assert.False(h.Game.IsReconnecting);
        Assert.Equal(OnlineGamePhase.Over, h.Game.Phase);
    }

    [Fact]
    public void TheOpponentsReturnTime_IsCountedDownUntilTheyReturn()
    {
        var h = new Harness();
        Assert.Null(h.Game.OpponentReturnSecondsLeft);

        h.Now = 5;
        h.OpponentAway(60_000);
        Assert.Equal(60, h.Game.OpponentReturnSecondsLeft!.Value, 3);

        h.Now = 20;
        Assert.Equal(45, h.Game.OpponentReturnSecondsLeft!.Value, 3);

        // The server decides the end; the countdown stops at 0.
        h.Now = 100;
        Assert.Equal(0, h.Game.OpponentReturnSecondsLeft!.Value, 3);

        h.OpponentBack();
        Assert.Null(h.Game.OpponentReturnSecondsLeft);
        Assert.Empty(h.Problems);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheState_GivesTheOpponentsReturnTime(bool isWhite)
    {
        var h = new Harness(isWhite);

        // Only the opponent's timer counts, even if the server sent both.
        h.State(away: new DisconnectTimersPayload
        {
            White = isWhite ? 1_000 : 42_000,
            Black = isWhite ? 42_000 : 1_000
        });
        Assert.Equal(42, h.Game.OpponentReturnSecondsLeft!.Value, 3);

        h.State();
        Assert.Null(h.Game.OpponentReturnSecondsLeft);
    }

    [Fact]
    public void TheGameOver_EndsTheOpponentsReturnTime()
    {
        var h = new Harness();
        h.OpponentAway(60_000);

        h.Over(GameResults.White, GameOverReasons.Abandonment);

        Assert.Null(h.Game.OpponentReturnSecondsLeft);
        Assert.Equal(GameOverReasons.Abandonment, h.Game.Reason);
    }

    [Fact]
    public void TheOpponentLeavingAnotherMatch_IsIgnored()
    {
        var h = new Harness();

        h.OpponentAway(60_000, matchId: "old");

        Assert.Null(h.Game.OpponentReturnSecondsLeft);
        Assert.Empty(h.Problems);
    }

    // ---- Against the real server. ----

    private sealed class FirstIsWhite : IMatchRandom
    {
        public bool FirstPlayerIsWhite() => true;
    }

    [Fact]
    public async Task TwoClients_PlayToCheckmate()
    {
        await using var server = await StartServerAsync();
        var (white, black) = await PairAsync(server);
        await using var _1 = white;
        await using var _2 = black;

        await PlayAsync(white, black, "f2", "f3");
        await PlayAsync(black, white, "e7", "e5");
        await PlayAsync(white, black, "g2", "g4");
        Assert.True(black.Game.TryMove(At("d8"), At("h4")));
        await white.WaitUntilAsync(() => white.Game.Phase == OnlineGamePhase.Over, "white's result");
        await black.WaitUntilAsync(() => black.Game.Phase == OnlineGamePhase.Over, "black's result");

        foreach (var player in new[] { white, black })
        {
            Assert.Equal(GameResults.Black, player.Game.Result);
            Assert.Equal(GameOverReasons.Checkmate, player.Game.Reason);
            Assert.Equal(4, player.Game.Position.History.Count);
            Assert.Equal(MatchmakingState.Idle, player.Client.State);
            Assert.True(player.Client.CanSearch);
            Assert.Empty(player.Ended);
            Assert.Empty(player.Problems);
        }
    }

    [Fact]
    public async Task TwoClients_AgreeADraw()
    {
        await using var server = await StartServerAsync();
        var (white, black) = await PairAsync(server);
        await using var _1 = white;
        await using var _2 = black;

        Assert.True(white.Game.OfferDraw());
        await black.WaitUntilAsync(() => black.Game.CanAnswerDraw, "the offer");
        Assert.True(black.Game.AcceptDraw());
        await white.WaitUntilAsync(() => white.Game.Phase == OnlineGamePhase.Over, "white's result");
        await black.WaitUntilAsync(() => black.Game.Phase == OnlineGamePhase.Over, "black's result");

        Assert.Equal(GameOverReasons.DrawAgreement, white.Game.Reason);
        Assert.Equal(GameResults.Draw, black.Game.Result);
        Assert.Empty(white.Problems);
        Assert.Empty(black.Problems);
    }

    [Fact]
    public async Task AClientDroppedInAMatch_ReconnectsAndGetsItBack()
    {
        // The server drops a client after 2 s of silence. White pings only when it connects, so it is
        // dropped again and again; Black pings often enough to stay.
        await using var server = await StartServerAsync(heartbeatTimeout: "00:00:02");

        // Black first, so that White, once connected, searches and is paired with no silent wait.
        await using var black = await MatchmakingClientTests.MatchmakingPlayer.StartAsync(
            server, "Black", new ConnectionSettings { PingInterval = TimeSpan.FromMilliseconds(300) });
        await black.WaitUntilAsync(() => black.Client.CanSearch, "black to connect");
        await using var white = await MatchmakingClientTests.MatchmakingPlayer.StartAsync(server, "White",
            new ConnectionSettings
            {
                PingInterval = TimeSpan.FromSeconds(60),
                ReceiveTimeout = TimeSpan.FromSeconds(60),
                MatchReconnectDelay = TimeSpan.FromMilliseconds(100),
                // Outside a match it would give up at once: only the match keeps it trying.
                MaxReconnectAttempts = 0
            });
        await white.WaitUntilAsync(() => white.Client.CanSearch, "white to connect");
        white.Client.Search();
        await white.WaitUntilAsync(() => white.Client.State == MatchmakingState.Searching, "white's search");
        black.Client.Search();
        await white.WaitUntilAsync(() => white.Game.Phase == OnlineGamePhase.Playing, "white's game");
        await black.WaitUntilAsync(() => black.Game.Phase == OnlineGamePhase.Playing, "black's game");
        string matchId = white.Client.CurrentMatch.MatchId;
        await PlayAsync(white, black, "e2", "e4");

        await white.WaitUntilAsync(() => white.Drops >= 1, "white to be dropped");
        await black.WaitUntilAsync(
            () => black.Received.Contains(MessageTypes.OpponentDisconnected), "black to hear of it");
        await white.WaitUntilAsync(
            () => white.Client.IsConnected && !white.Game.IsReconnecting, "white to get the match back");

        Assert.Equal(MatchmakingState.InMatch, white.Client.State);
        Assert.Equal(matchId, white.Client.CurrentMatch.MatchId);
        Assert.Equal(OnlineGamePhase.Playing, white.Game.Phase);
        Assert.Equal(FenAfter("e2e4"), white.Game.Position.ToFen());
        Assert.Empty(white.Ended);

        await black.WaitUntilAsync(
            () => black.Received.Contains(MessageTypes.OpponentReconnected), "black to see white return");
        await PlayAsync(black, white, "e7", "e5");
        Assert.Empty(white.Problems);
        Assert.Empty(black.Problems);
    }

    [Fact]
    public async Task ARestartedClient_GetsItsMatchBack()
    {
        await using var server = await StartServerAsync();
        var (white, black) = await PairAsync(server);
        await using var _1 = white;
        await using var _2 = black;
        string matchId = white.Client.CurrentMatch.MatchId;

        // A proper close: the game is closed. The opponent starts counting.
        await white.StopAsync();
        await black.WaitUntilAsync(() => black.Game.OpponentReturnSecondsLeft != null, "black to hear of it");
        Assert.Equal(60, black.Game.OpponentReturnSecondsLeft!.Value, 3);

        await using var again = await MatchmakingClientTests.MatchmakingPlayer.StartAsync(server, "White");
        await again.WaitUntilAsync(() => again.Game.Phase == OnlineGamePhase.Playing, "the match to come back");

        Assert.Equal(matchId, again.Client.CurrentMatch.MatchId);
        Assert.True(again.Client.CurrentMatch.IsWhite);
        Assert.True(again.Game.CanMove);
        Assert.Null(again.Game.OpponentReturnSecondsLeft);
        await black.WaitUntilAsync(() => black.Game.OpponentReturnSecondsLeft == null, "black to see white return");

        await PlayAsync(again, black, "d2", "d4");
        Assert.Empty(again.Problems);
        Assert.Empty(black.Problems);
    }

    [Fact]
    public async Task AResultMissedWhileAway_IsReportedAfterTheNextLogin()
    {
        await using var server = await StartServerAsync();
        var (white, black) = await PairAsync(server);
        await using var _1 = white;
        await using var _2 = black;
        string matchId = white.Client.CurrentMatch.MatchId;

        await white.StopAsync();
        await black.WaitUntilAsync(() => black.Game.OpponentReturnSecondsLeft != null, "black to hear of it");
        Assert.True(black.Game.Resign());
        await black.WaitUntilAsync(() => black.Game.Phase == OnlineGamePhase.Over, "black's result");

        await using var again = await MatchmakingClientTests.MatchmakingPlayer.StartAsync(server, "White");
        await again.WaitUntilAsync(() => again.Missed.Count == 1, "the missed result");

        GameOverPayload missed = again.Missed[0];
        Assert.Equal(matchId, missed.MatchId);
        Assert.Equal(GameResults.White, missed.Result);
        Assert.Equal(GameOverReasons.Resignation, missed.Reason);
        Assert.Equal(MatchmakingState.Idle, again.Client.State);
        Assert.Equal(OnlineGamePhase.None, again.Game.Phase);
        Assert.True(again.Client.CanSearch);
        Assert.Empty(again.Problems);
    }

    private static Task<RunningServer> StartServerAsync(string heartbeatTimeout = "00:00:30") =>
        RunningServer.StartAsync(
            heartbeatTimeout: heartbeatTimeout,
            configureServices: services => services.AddSingleton<IMatchRandom>(new FirstIsWhite()));

    private static async Task<(MatchmakingClientTests.MatchmakingPlayer White,
        MatchmakingClientTests.MatchmakingPlayer Black)> PairAsync(RunningServer server)
    {
        var white = await MatchmakingClientTests.MatchmakingPlayer.StartAsync(server, "White");
        var black = await MatchmakingClientTests.MatchmakingPlayer.StartAsync(server, "Black");
        await white.WaitUntilAsync(() => white.Client.CanSearch, "white to connect");
        await black.WaitUntilAsync(() => black.Client.CanSearch, "black to connect");
        white.Client.Search();
        await white.WaitUntilAsync(() => white.Client.State == MatchmakingState.Searching, "white's search");
        black.Client.Search();
        await white.WaitUntilAsync(() => white.Game.Phase == OnlineGamePhase.Playing, "white's game");
        await black.WaitUntilAsync(() => black.Game.Phase == OnlineGamePhase.Playing, "black's game");
        return (white, black);
    }

    // Plays a move and waits until both clients have it confirmed.
    private static async Task PlayAsync(
        MatchmakingClientTests.MatchmakingPlayer mover, MatchmakingClientTests.MatchmakingPlayer other,
        string from, string to)
    {
        Assert.True(mover.Game.TryMove(At(from), At(to)));
        await mover.WaitUntilAsync(() => !mover.Game.IsMovePending, "the confirmation");
        await other.WaitUntilAsync(() => other.Game.CanMove, "the other player's turn");
    }
}
