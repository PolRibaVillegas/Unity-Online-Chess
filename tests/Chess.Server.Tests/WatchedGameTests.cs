using Chess.Core;
using Chess.Protocol;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;
using ChessClient.Net;
using Microsoft.Extensions.DependencyInjection;

namespace Chess.Server.Tests;

/// <summary>The client's side of watching a match: first alone with made-up replies, then against the real server.</summary>
public class WatchedGameTests
{
    private const string Start = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    private sealed class Harness
    {
        private int _lastId;
        private readonly List<string> _moves = new();

        public Harness(params string[] moves)
        {
            Router = new MessageRouter(Problems.Add);
            Game = new WatchedGame(Router, Send, Problems.Add, () => Now);
            Game.Started += () => Starts++;
            Game.Refused += code => Refusals.Add(code);
            Game.Changed += () => Changes++;
            Game.OnConnectionStateChanged(ConnectionState.Connected);
            Game.Watch("m1");
            State(moves);
        }

        public MessageRouter Router { get; }

        public WatchedGame Game { get; }

        public double Now { get; set; }

        public bool IsOffline { get; set; }

        public int Starts { get; private set; }

        public int Changes { get; private set; }

        public List<string?> Refusals { get; } = new();

        public List<string> Problems { get; } = new();

        public List<(string Type, string Id)> Sent { get; } = new();

        public void Receive(string type, string? id, object payload)
        {
            Assert.True(ProtocolCodec.TryDecode(
                ProtocolCodec.Encode(type, id, payload), out MessageEnvelope envelope, out string error), error);
            Router.Dispatch(envelope);
        }

        // The reply to the last request.
        public void State(string[] moves, DisconnectTimersPayload? away = null, int viewers = 1, string? fen = null)
        {
            _moves.Clear();
            _moves.AddRange(moves);
            Receive(MessageTypes.WatchState, Sent[^1].Id, new WatchStatePayload
            {
                White = new WatchedPlayerPayload { Name = "Anna", Elo = 1250 },
                Black = new WatchedPlayerPayload { Name = "Bob", Elo = 1190 },
                InitialSeconds = 300,
                Viewers = viewers,
                State = new MatchStatePayload
                {
                    MatchId = "m1", StartFen = Start, Fen = fen ?? Fen(moves), Status = MatchStatuses.Ongoing,
                    Moves = moves.Select(m => new PlayedMovePayload { From = m[..2], To = m[2..4], Promotion = PromotionOf(m), MsLeft = 290_000 }).ToList(),
                    Clocks = Clocks(290_000, 290_000), DisconnectMsLeft = away
                }
            });
        }

        public void Move(string move, long white = 280_000, long black = 280_000, string? fen = null, int? ply = null)
        {
            _moves.Add(move);
            Receive(MessageTypes.WatchMove, null, new MoveAppliedPayload
            {
                MatchId = "m1", Ply = ply ?? _moves.Count, From = move[..2], To = move[2..4], Promotion = PromotionOf(move),
                Fen = fen ?? Fen(_moves), Clocks = Clocks(white, black)
            });
        }

        public void Over(EloChangesPayload? elo = null, string result = GameResults.White) =>
            Receive(MessageTypes.WatchOver, null, new WatchOverPayload
            {
                MatchId = "m1", Result = result, Reason = GameOverReasons.Resignation, Clocks = Clocks(250_000, 240_000), Elo = elo
            });

        public void Error(string code) =>
            Receive(MessageTypes.Error, Sent[^1].Id, new ErrorPayload { Code = code, Message = "No." });

        private string? Send(string type, object payload)
        {
            if (IsOffline) return null;

            Sent.Add((type, "r" + ++_lastId));
            return Sent[^1].Id;
        }
    }

    private static string Fen(IEnumerable<string> moves)
    {
        GameState game = GameState.NewGame();
        foreach (string move in moves) Assert.True(game.TryApply(M(move)));
        return game.ToFen();
    }

    // Such as "e2e4", or "b7a8knight" for a promotion.
    private static Move M(string move)
    {
        Assert.True(Square.TryParse(move[..2], out Square from));
        Assert.True(Square.TryParse(move[2..4], out Square to));
        return new Move(from, to, StandardPieces.All.SingleOrDefault(piece => piece.Id == PromotionOf(move)));
    }

    private static string? PromotionOf(string move) => move.Length > 4 ? move[4..] : null;

    private static ClocksPayload Clocks(long white, long black, long grace = 0) => new()
    {
        White = new PlayerClockPayload { MsLeft = white, GraceMsLeft = grace },
        Black = new PlayerClockPayload { MsLeft = black, GraceMsLeft = grace }
    };

    [Fact]
    public void AMatch_IsShownWithItsMovesPlayersAndClocks()
    {
        var h = new Harness("e2e4");

        Assert.Equal((MessageTypes.Watch, 1), (Assert.Single(h.Sent).Type, h.Starts));
        Assert.Equal((WatchPhase.Watching, "Anna", "Bob", 1), (h.Game.Phase, h.Game.White.Name, h.Game.Black.Name, h.Game.Viewers));
        Assert.True(h.Game.IsAtNewest);
        Assert.Equal(PlayerColor.Black, h.Game.RunningClock);
        h.Now = 5;
        Assert.Equal((290d, 285d), (h.Game.SecondsLeft(PlayerColor.White), h.Game.SecondsLeft(PlayerColor.Black)));
        Assert.Equal("Black to move", WatchTexts.Status(h.Game, ""));
    }

    [Fact]
    public void ANewMove_IsFollowed_UnlessAnEarlierPositionIsShown()
    {
        var h = new Harness("e2e4");
        MoveLine line = h.Game.Line;
        h.Move("e7e5");
        Assert.Equal((2, true), (line.Ply, h.Game.IsAtNewest));

        line.GoToMainLine(1);
        h.Move("g1f3", white: 270_000);

        Assert.Equal((1, 3, false), (line.Ply, line.MainLine.Count, h.Game.IsAtNewest));
        Assert.Equal(WatchTexts.EarlierPosition, WatchTexts.Status(h.Game, ""));
        // The clocks are still those of now.
        Assert.Equal(270, h.Game.SecondsLeft(PlayerColor.White));
        line.GoToEnd();
        h.Move("b8c6");
        Assert.Equal((4, true), (line.Ply, h.Game.IsAtNewest));
        Assert.Same(line, h.Game.Line);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void ACheck_IsInTheStatus()
    {
        var h = new Harness("e2e4", "f7f5");
        h.Move("d1h5");
        Assert.Equal("Black to move\nCheck!", WatchTexts.Status(h.Game, ""));
    }

    [Fact]
    public void AfterTheResult_TheClocksFollowThePositionAndTheMatchStays()
    {
        var h = new Harness();
        h.Move("e2e4", white: 280_000, black: 300_000);
        h.Move("e7e5", white: 280_000, black: 270_000);
        h.Over(new EloChangesPayload
        {
            White = new EloChangePayload { Before = 1250, After = 1263 },
            Black = new EloChangePayload { Before = 1190, After = 1177 }
        });

        Assert.Equal((WatchPhase.Over, GameResults.White, 0), (h.Game.Phase, h.Game.Result, h.Game.Viewers));
        Assert.Equal("White wins\nResignation\nWhite: 1263 (+13)\nBlack: 1177 (-13)", WatchTexts.Status(h.Game, ""));
        Assert.Null(h.Game.RunningClock);
        Assert.Equal((250d, 240d), (h.Game.SecondsLeft(PlayerColor.White), h.Game.SecondsLeft(PlayerColor.Black)));
        h.Game.Line.GoToMainLine(1);
        Assert.Equal((280d, 300d), (h.Game.SecondsLeft(PlayerColor.White), h.Game.SecondsLeft(PlayerColor.Black)));

        // A connection that is lost afterwards changes nothing, and leaving tells the server nothing.
        h.Game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        h.Game.OnConnectionStateChanged(ConnectionState.Connected);
        Assert.False(h.Game.IsReconnecting);
        h.Game.Stop();
        Assert.Equal(WatchPhase.None, h.Game.Phase);
        Assert.Single(h.Sent);
    }

    [Fact]
    public void AMatchThatWasNotRated_SaysSo()
    {
        var h = new Harness();
        h.Over(result: GameResults.Draw);
        Assert.Equal("Draw\nResignation\nNot rated", WatchTexts.Status(h.Game, ""));
    }

    [Fact]
    public void OfflinePlayers_AreShown_AndBothStopTheClocks()
    {
        var h = new Harness("e2e4");
        h.Receive(MessageTypes.WatchStatus, null, new WatchStatusPayload
        {
            MatchId = "m1", Clocks = Clocks(290_000, 280_000), DisconnectMsLeft = new DisconnectTimersPayload { White = 60_000 }
        });
        h.Now = 17.5;
        Assert.Equal("White disconnected\n0:43 left to return", WatchTexts.Away(h.Game));
        Assert.Equal(262.5, h.Game.SecondsLeft(PlayerColor.Black));

        h.Receive(MessageTypes.WatchStatus, null, new WatchStatusPayload
        {
            MatchId = "m1", Clocks = Clocks(290_000, 262_500),
            DisconnectMsLeft = new DisconnectTimersPayload { White = 42_500, Black = 60_000 }
        });
        h.Now = 30;
        Assert.Equal("Both players\ndisconnected", WatchTexts.Away(h.Game));
        Assert.Null(h.Game.RunningClock);
        Assert.Equal(262.5, h.Game.SecondsLeft(PlayerColor.Black));

        h.Receive(MessageTypes.WatchStatus, null, new WatchStatusPayload { MatchId = "m1", Clocks = Clocks(290_000, 262_500) });
        Assert.Null(WatchTexts.Away(h.Game));
        h.Now = 32.5;
        Assert.Equal(260, h.Game.SecondsLeft(PlayerColor.Black));
    }

    [Theory]
    [InlineData(ErrorCodes.NoMatch, "This match has already ended.")]
    [InlineData(ErrorCodes.TooManyViewers, "This match has too many viewers.")]
    [InlineData("other", "The match could not be opened. Try again.")]
    public void ARefusal_IsTold_AndAnotherMatchCanBeAsked(string code, string text)
    {
        var h = new Harness();
        h.Game.Stop();
        h.Game.Watch("m1");
        Assert.Equal(WatchPhase.Asking, h.Game.Phase);

        h.Error(code);

        Assert.Equal((WatchPhase.None, code), (h.Game.Phase, Assert.Single(h.Refusals)));
        Assert.Equal(text, WatchTexts.Refused(code));
        h.Game.Watch("m1");
        h.State(Array.Empty<string>());
        Assert.Equal(2, h.Starts);
    }

    [Fact]
    public void LeavingWhileAsking_NeverOpensTheMatch()
    {
        var h = new Harness();
        h.Game.Stop();
        h.Game.Watch("m1");
        string id = h.Sent[^1].Id;
        h.Game.Stop();
        Assert.Equal(MessageTypes.Unwatch, h.Sent[^1].Type);

        h.Sent.Add((MessageTypes.Watch, id));
        h.State(Array.Empty<string>());

        Assert.Equal((WatchPhase.None, 1), (h.Game.Phase, h.Starts));
    }

    [Fact]
    public void WithoutAConnection_AMatchCannotBeOpened()
    {
        var h = new Harness();
        h.Game.Stop();
        h.IsOffline = true;
        h.Game.Watch("m1");
        Assert.Equal((WatchPhase.None, (string?)null), (h.Game.Phase, Assert.Single(h.Refusals)));

        h.IsOffline = false;
        h.Game.Watch("m1");
        h.Game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        Assert.Equal((WatchPhase.None, 2), (h.Game.Phase, h.Refusals.Count));
    }

    [Fact]
    public void ALostConnection_IsFollowedByTheMissingMoves()
    {
        var h = new Harness("e2e4", "e7e5");
        h.Game.Line.GoToMainLine(1);
        h.Game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        Assert.True(h.Game.IsReconnecting);
        Assert.Equal("Reconnecting...\nRetry 1", WatchTexts.Status(h.Game, "Retry 1"));
        h.Game.OnConnectionStateChanged(ConnectionState.Connecting);
        h.Game.OnConnectionStateChanged(ConnectionState.Connected);
        Assert.Equal((MessageTypes.Watch, 2), (h.Sent[^1].Type, h.Sent.Count));

        h.State(new[] { "e2e4", "e7e5", "g1f3", "b8c6" }, viewers: 4);

        Assert.False(h.Game.IsReconnecting);
        // Where the viewer was looking.
        Assert.Equal((1, 4, 4, 1), (h.Game.Line.Ply, h.Game.Line.MainLine.Count, h.Game.Viewers, h.Starts));
        h.Move("f1b5");
        Assert.Equal(5, h.Game.Line.MainLine.Count);
        Assert.Empty(h.Problems);
    }

    [Theory]
    [InlineData(ErrorCodes.NoMatch, WatchTexts.EndedWhileAway)]
    [InlineData(ErrorCodes.TooManyViewers, WatchTexts.Lost)]
    public void AMatchThatIsGoneAfterReconnecting_KeepsItsMoves(string code, string text)
    {
        var h = new Harness("e2e4", "e7e5");
        h.Game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        h.Game.OnConnectionStateChanged(ConnectionState.Connected);

        h.Error(code);

        Assert.Equal((WatchPhase.Over, text), (h.Game.Phase, WatchTexts.Status(h.Game, "")));
        Assert.Empty(h.Refusals);
        h.Game.Line.GoToMainLine(1);
        Assert.Equal(290, h.Game.SecondsLeft(PlayerColor.White));
    }

    [Fact]
    public void AMoveThatDoesNotFit_AsksForTheMatchAgain()
    {
        var h = new Harness("e2e4");
        h.Move("g8f6", fen: "x", ply: 3);
        Assert.Equal((MessageTypes.Watch, 1), (h.Sent[^1].Type, h.Problems.Count));

        // The news until then is in the reply.
        h.Move("b1c3", fen: "x");
        Assert.Equal((2, 1), (h.Sent.Count, h.Game.Line.MainLine.Count));
        h.State(new[] { "e2e4", "e7e5", "g1f3" });
        Assert.Equal((3, 3), (h.Game.Line.Ply, h.Game.Line.MainLine.Count));

        // An old move changes nothing.
        h.Move("e7e5", fen: "x", ply: 2);
        Assert.Equal((2, 3), (h.Sent.Count, h.Game.Line.MainLine.Count));
    }

    [Fact]
    public void ALegalMoveWithAnotherPosition_AsksForTheMatchAgain()
    {
        var h = new Harness("e2e4");
        h.Move("e7e5", fen: Start);
        Assert.Equal((MessageTypes.Watch, 2, 1), (h.Sent[^1].Type, h.Sent.Count, h.Game.Line.MainLine.Count));

        h.State(new[] { "e2e4", "e7e5" });
        h.Move("g1f3");
        Assert.Equal((3, 1), (h.Game.Line.Ply, h.Problems.Count));
    }

    [Fact]
    public void APromotion_IsPlayedAsTheServerSaysIt()
    {
        string[] before = { "a2a4", "b7b5", "a4b5", "a7a6", "b5a6", "c8b7", "a6b7", "h7h6" };
        var h = new Harness(before);
        h.Move("b7a8knight");
        Assert.Equal("bxa8=N", h.Game.Line.MainLine[^1].San);

        h = new Harness(before.Append("b7a8rook").ToArray());
        Assert.Equal("bxa8=R", h.Game.Line.MainLine[^1].San);
        Assert.Empty(h.Problems);
    }

    [Fact]
    public void TheOldResultOfAMatchAskedForAgain_IsIgnored()
    {
        var h = new Harness("e2e4");
        h.Game.Stop();
        h.Game.Watch("m1");
        h.Over();
        Assert.Equal((WatchPhase.Asking, 0), (h.Game.Phase, h.Refusals.Count));
        h.Error(ErrorCodes.NoMatch);
        Assert.Equal((WatchPhase.None, 1), (h.Game.Phase, h.Refusals.Count));
    }

    [Fact]
    public void AStateThatMakesNoSense_EndsTheWatching()
    {
        var h = new Harness("e2e4");
        h.Game.Stop();
        h.Game.Watch("m1");
        h.State(Array.Empty<string>(), fen: Fen(new[] { "e2e4" }));
        Assert.Equal((WatchPhase.None, 1, 1), (h.Game.Phase, h.Refusals.Count, h.Starts));
        Assert.Equal(MessageTypes.Unwatch, h.Sent[^1].Type);

        // Other moves than those already shown.
        h = new Harness("e2e4");
        h.Game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        h.Game.OnConnectionStateChanged(ConnectionState.Connected);
        h.State(new[] { "d2d4" });
        Assert.Equal((WatchPhase.Over, WatchTexts.Lost), (h.Game.Phase, WatchTexts.Status(h.Game, "")));
    }

    [Fact]
    public void NewsOfAnotherMatch_IsIgnored()
    {
        var h = new Harness("e2e4");
        int changes = h.Changes;
        h.Receive(MessageTypes.Viewers, null, new ViewersPayload { MatchId = "m2", Count = 9 });
        h.Receive(MessageTypes.WatchOver, null, new WatchOverPayload
        {
            MatchId = "m2", Result = GameResults.Draw, Reason = GameOverReasons.Stalemate, Clocks = Clocks(1, 1)
        });
        Assert.Equal((changes, WatchPhase.Watching, 1), (h.Changes, h.Game.Phase, h.Game.Viewers));

        h.Receive(MessageTypes.Viewers, null, new ViewersPayload { MatchId = "m1", Count = 9 });
        Assert.Equal(9, h.Game.Viewers);
    }

    [Fact]
    public void APlayer_SeesTheNumberOfViewers_UntilTheConnectionIsLost()
    {
        var router = new MessageRouter(_ => { });
        var game = new OnlineGame(router, (_, _) => "id", _ => { }, () => 0);
        game.Begin(new MatchInfo("m1", true, "Bob", 1200, 300, 0));
        void Tell(string match, int count)
        {
            Assert.True(ProtocolCodec.TryDecode(ProtocolCodec.Encode(
                MessageTypes.Viewers, null, new ViewersPayload { MatchId = match, Count = count }), out MessageEnvelope e, out _));
            router.Dispatch(e);
        }

        Tell("m1", 3);
        Tell("m2", 8);
        Assert.Equal(3, game.Viewers);
        game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        Assert.Equal(0, game.Viewers);
    }

    [Fact]
    public void AMoveLine_IsExtendedOnlyWithLegalMoves()
    {
        var line = new MoveLine(moves: new[] { M("e2e4") });
        Assert.False(line.TryExtend(M("e4e5")));
        Assert.Single(line.MainLine);
        line.GoToStart();
        Assert.True(line.TryExtend(M("e7e5")));
        Assert.Equal((0, 2), (line.Ply, line.MainLine.Count));
        line.GoToEnd();
        Assert.True(line.TryExtend(M("g1f3")));
        Assert.Equal((3, "Nf3"), (line.Ply, line.Position.History[^1].San));

        // From a side line, whose moves are not part of the match.
        Assert.True(line.TryMove(M("d7d6")));
        Assert.True(line.TryExtend(M("b8c6")));
        Assert.Equal((4, 4, true), (line.Ply, line.MainLine.Count, line.IsInSideLine));
        line.GoToMainLine(4);
        Assert.Equal(Fen(new[] { "e2e4", "e7e5", "g1f3", "b8c6" }), line.Position.ToFen());
    }

    [Fact]
    public void ALineThatGrowsByItself_IsExtendedFromItsRealEnd()
    {
        var line = new MoveLine(extendsMain: true);
        Assert.True(line.TryExtend(M("e2e4")));
        Assert.True(line.TryMove(M("e7e5")));
        Assert.True(line.TryExtend(M("g1f3")));
        line.Clear();
        Assert.True(line.TryExtend(M("d2d4")));
        Assert.Equal(Fen(new[] { "d2d4" }), line.Position.ToFen());
    }

    // ---- Against the real server ----

    private sealed class FirstIsWhite : IMatchRandom
    {
        public bool FirstPlayerIsWhite() => true;
    }

    private sealed class Client : IDisposable
    {
        private System.Net.WebSockets.ClientWebSocket _socket;
        private int _lastId;

        public Client(System.Net.WebSockets.ClientWebSocket socket)
        {
            _socket = socket;
            Router = new MessageRouter(Problems.Add);
            Game = new WatchedGame(Router, Send, Problems.Add, () => 0);
            Play = new OnlineGame(Router, Send, Problems.Add, () => 0);
        }

        public MessageRouter Router { get; }

        public WatchedGame Game { get; }

        public OnlineGame Play { get; }

        public List<string> Problems { get; } = new();

        public string? Send(string type, object? payload)
        {
            string id = "c" + ++_lastId;
            _socket.SendTextAsync(ProtocolCodec.Encode(type, id, payload)).GetAwaiter().GetResult();
            return id;
        }

        public async Task UntilAsync(Func<bool> done)
        {
            while (!done()) Router.Dispatch(await _socket.ReceiveMessageAsync());
        }

        public void LoseConnection()
        {
            _socket.Abort();
            _socket.Dispose();
            Game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        }

        public void Reconnect(System.Net.WebSockets.ClientWebSocket socket)
        {
            _socket = socket;
            Game.OnConnectionStateChanged(ConnectionState.Connected);
        }

        public void Dispose() => _socket.Dispose();
    }

    [Fact]
    public async Task AWholeMatch_IsWatchedOnTheRealServer()
    {
        await using RunningServer server = await RunningServer.StartAsync(
            configureServices: services => services.AddSingleton<IMatchRandom>(new FirstIsWhite()));
        using var white = new Client(await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("White")));
        using var black = new Client(await server.ConnectAuthenticatedAsync(await server.CreateSessionAsync("Black")));
        string viewerToken = await server.CreateSessionAsync("Viewer");
        using var viewer = new Client(await server.ConnectAuthenticatedAsync(viewerToken));
        foreach (Client player in new[] { white, black })
        {
            player.Router.On<MatchFoundPayload>(MessageTypes.MatchFound, (found, _) => player.Play.Begin(
                new MatchInfo(found.MatchId, found.Color == MatchColors.White, found.OpponentName, found.OpponentElo, 300, 0)));
            bool queued = false;
            player.Router.On(MessageTypes.QueueStatus, _ => queued = true);
            player.Send(MessageTypes.QueueJoin, null);
            await player.UntilAsync(() => queued);
        }

        await white.UntilAsync(() => white.Play.Phase == OnlineGamePhase.Playing);
        await black.UntilAsync(() => black.Play.Phase == OnlineGamePhase.Playing);

        viewer.Game.Watch(white.Play.Match.MatchId);
        await viewer.UntilAsync(() => viewer.Game.Phase == WatchPhase.Watching);
        await white.UntilAsync(() => white.Play.Viewers == 1);
        await black.UntilAsync(() => black.Play.Viewers == 1);

        string[] moves = { "f2f3", "e7e5", "g2g4", "d8h4" };
        for (int i = 0; i < moves.Length; i++)
        {
            // The viewer misses the second move, and is back before the third.
            if (i == 1)
            {
                await viewer.UntilAsync(() => viewer.Game.Line.Ply == 1);
                viewer.LoseConnection();
            }
            else if (i == 2)
            {
                await white.UntilAsync(() => white.Play.CanMove);
                viewer.Reconnect(await server.ConnectAuthenticatedAsync(viewerToken));
                await viewer.UntilAsync(() => !viewer.Game.IsReconnecting);
                Assert.Equal(2, viewer.Game.Line.Ply);
            }

            Client mover = i % 2 == 0 ? white : black;
            await mover.UntilAsync(() => mover.Play.CanMove);
            Assert.True(mover.Play.TryMove(M(moves[i]).From, M(moves[i]).To));
        }

        await viewer.UntilAsync(() => viewer.Game.Phase == WatchPhase.Over);
        Assert.Equal((4, "Qh4#"), (viewer.Game.Line.Ply, viewer.Game.Line.MainLine[^1].San));
        Assert.Equal("Black wins\nCheckmate\nWhite: 1184 (-16)\nBlack: 1216 (+16)", WatchTexts.Status(viewer.Game, ""));
        Assert.Empty(viewer.Problems);
    }
}
