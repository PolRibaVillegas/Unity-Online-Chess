using Chess.Core;
using Chess.Protocol;
using Chess.Protocol.Messages;
using ChessClient.Net;

namespace Chess.Server.Tests;

/// <summary>The texts of the online game, and the parts of OnlineGame the screen needs for them.</summary>
public class OnlineGameTextsTests
{
    private const string Start = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";

    private readonly MessageRouter _router;
    private readonly OnlineGame _game;
    private readonly List<(string Type, string Id)> _sent = new();

    public OnlineGameTextsTests()
    {
        _router = new MessageRouter(_ => { });
        _game = new OnlineGame(_router, Send, _ => { }, () => 0);
    }

    private string Send(string type, object payload)
    {
        string id = "r" + (_sent.Count + 1);
        _sent.Add((type, id));
        return id;
    }

    private void Begin(bool isWhite = true) =>
        _game.Begin(new MatchInfo("m1", isWhite, "Opponent", 1337, 300, 0));

    private void Receive(string type, string? id, object payload)
    {
        Assert.True(ProtocolCodec.TryDecode(
            ProtocolCodec.Encode(type, id, payload), out MessageEnvelope envelope, out string error), error);
        _router.Dispatch(envelope);
    }

    private static ClocksPayload Clocks() => new()
    {
        White = new PlayerClockPayload { MsLeft = 300_000, GraceMsLeft = 10_000 },
        Black = new PlayerClockPayload { MsLeft = 300_000, GraceMsLeft = 10_000 }
    };

    private void State(string fen = Start, string? currentFen = null) =>
        Receive(MessageTypes.MatchState, null, new MatchStatePayload
        {
            MatchId = "m1",
            StartFen = fen,
            Moves = new List<PlayedMovePayload>(),
            Fen = currentFen ?? fen,
            Status = MatchStatuses.Ongoing,
            Clocks = Clocks()
        });

    private void Over(string result, string reason, string color = MatchColors.White, bool rated = true) =>
        Receive(MessageTypes.GameOver, null, new GameOverPayload
        {
            MatchId = "m1", Color = color, Result = result, Reason = reason, Clocks = Clocks(),
            Elo = !rated ? null : new EloChangesPayload
            {
                White = new EloChangePayload { Before = 1200, After = 1184 },
                Black = new EloChangePayload { Before = 1200, After = 1216 }
            }
        });

    [Fact]
    public void TheStatus_FollowsTheGame()
    {
        Assert.Equal("", OnlineGameTexts.Status(_game));

        Begin();
        Assert.Equal(OnlineGameTexts.Starting, OnlineGameTexts.Status(_game));

        State();
        Assert.Equal("Your move", OnlineGameTexts.Status(_game));

        Assert.True(_game.TryMove(new Square(4, 1), new Square(4, 3)));
        Assert.Equal("Opponent's move", OnlineGameTexts.Status(_game));
    }

    [Fact]
    public void Reconnecting_IsSaidUntilTheMatchComesBack()
    {
        Begin();
        State();

        _game.OnConnectionStateChanged(ConnectionState.WaitingToReconnect);
        Assert.Equal(OnlineGameTexts.Reconnecting, OnlineGameTexts.Status(_game));

        _game.OnConnectionStateChanged(ConnectionState.Connected);
        Assert.Equal(OnlineGameTexts.Reconnecting, OnlineGameTexts.Status(_game));

        State();
        Assert.Equal("Your move", OnlineGameTexts.Status(_game));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(60.0, "Opponent disconnected\n1:00 left to return")]
    [InlineData(41.2, "Opponent disconnected\n0:42 left to return")]
    [InlineData(0.0, "Opponent disconnected\n0:00 left to return")]
    public void TheOpponentsReturnTime_IsRoundedUp(double? seconds, string? expected) =>
        Assert.Equal(expected, OnlineGameTexts.OpponentAway(seconds));

    [Theory]
    [InlineData(ConnectionState.WaitingToReconnect, 3, 1.2, "Retry 3 in 2 s")]
    [InlineData(ConnectionState.WaitingToReconnect, 3, -0.5, "Retry 3...")]
    [InlineData(ConnectionState.Connecting, 0, 0.0, "Connecting...")]
    [InlineData(ConnectionState.Connected, 0, 0.0, "Getting the match back...")]
    [InlineData(ConnectionState.Disconnected, 0, 0.0, "Not connected")]
    public void TheReconnectingDetail_FollowsTheConnection(
        ConnectionState state, int retry, double seconds, string expected) =>
        Assert.Equal(expected, OnlineGameTexts.ReconnectingDetail(state, retry, seconds));

    [Fact]
    public void ACheck_IsSaid()
    {
        Begin(isWhite: false);
        State("4k3/8/8/8/8/8/8/4RK2 b - - 0 1");

        Assert.Equal("Your move\nCheck!", OnlineGameTexts.Status(_game));
    }

    [Fact]
    public void ARejectedMove_IsSaidUntilTheNextOne()
    {
        Begin();
        State();
        Assert.True(_game.TryMove(new Square(4, 1), new Square(4, 3)));

        Receive(MessageTypes.MoveRejected, _sent[^1].Id,
            new MoveRejectedPayload { MatchId = "m1", Reason = "illegal_move" });
        State();

        Assert.True(_game.WasMoveRejected);
        Assert.Equal("Move rejected\nYour move", OnlineGameTexts.Status(_game));

        Assert.True(_game.TryMove(new Square(4, 1), new Square(4, 3)));
        Assert.False(_game.WasMoveRejected);
    }

    [Fact]
    public void ABadFirstState_CanOnlyBeResigned()
    {
        int changes = 0;
        Begin();
        _game.Changed += () => changes++;

        State(currentFen: "4k3/8/8/8/8/8/8/4K3 w - - 0 1");

        Assert.Equal(1, changes);
        Assert.True(_game.IsStateInvalid);
        Assert.Equal(OnlineGameTexts.LoadFailed, OnlineGameTexts.Status(_game));
        Assert.False(_game.CanMove);
        Assert.False(_game.CanOfferDraw);
        Assert.True(_game.Resign());
        Assert.Equal(MessageTypes.Resign, _sent[^1].Type);
        Assert.False(_game.CanResign);

        Over(GameResults.Black, GameOverReasons.Resignation);
        Assert.Null(_game.Position);
        Assert.Equal("You lose\nResignation\nElo 1184 (-16)", OnlineGameTexts.Status(_game));
    }

    [Fact]
    public void ABadLaterState_IsSaidUntilAGoodOne()
    {
        Begin();
        State();

        State(currentFen: "4k3/8/8/8/8/8/8/4K3 w - - 0 1");
        Assert.Equal(OnlineGameTexts.UpdateFailed, OnlineGameTexts.Status(_game));
        Assert.False(_game.CanMove);
        Assert.False(_game.CanOfferDraw);
        Assert.True(_game.CanResign);

        State();
        Assert.False(_game.IsStateInvalid);
        Assert.Equal("Your move", OnlineGameTexts.Status(_game));
    }

    // The server confirms the last of these moves, such as "e2e4", played from the start.
    private void Applied(params string[] moves)
    {
        GameState game = GameState.NewGame();
        foreach (string move in moves)
        {
            Assert.True(Square.TryParse(move[..2], out Square from));
            Assert.True(Square.TryParse(move[2..], out Square to));
            Assert.True(game.TryApply(new Move(from, to)));
        }

        Receive(MessageTypes.MoveApplied, null, new MoveAppliedPayload
        {
            MatchId = "m1",
            Ply = moves.Length,
            From = moves[^1][..2],
            To = moves[^1][2..],
            Fen = game.ToFen(),
            Clocks = Clocks()
        });
    }

    private void Offered(string by) =>
        Receive(MessageTypes.DrawOffered, null, new DrawOfferedPayload { MatchId = "m1", By = by });

    private void Declined() =>
        Receive(MessageTypes.DrawDeclined, null, new DrawDeclinedPayload { MatchId = "m1" });

    [Fact]
    public void TheDrawButton_ShowsTheOfferAndThenTheWait()
    {
        Begin();
        State();
        Assert.Equal("Offer draw", OnlineGameTexts.DrawButton(_game));

        Offered(MatchColors.White);
        Assert.Equal("Draw offered", OnlineGameTexts.DrawButton(_game));

        Declined();
        Assert.Equal("Offer draw (5 moves)", OnlineGameTexts.DrawButton(_game));
        Assert.False(_game.CanOfferDraw);

        string[] moves = { "a2a3", "a7a6", "b2b3", "b7b6", "c2c3", "c7c6", "d2d3", "d7d6", "e2e3" };
        for (int count = 1; count <= moves.Length; count++)
        {
            Applied(moves[..count]);
            if (count == 7) Assert.Equal("Offer draw (1 move)", OnlineGameTexts.DrawButton(_game));
        }

        Assert.Equal(0, _game.MovesUntilDrawOffer);
        Assert.Equal("Offer draw", OnlineGameTexts.DrawButton(_game));
        Assert.True(_game.CanOfferDraw);
    }

    [Fact]
    public void ADeclinedOffer_IsSaidUntilTheNextMove()
    {
        Begin();
        State();
        Offered(MatchColors.White);

        Declined();
        Assert.Equal("Draw declined\nYour move", OnlineGameTexts.Status(_game));

        Assert.True(_game.TryMove(new Square(4, 1), new Square(4, 3)));
        Assert.Equal("Opponent's move", OnlineGameTexts.Status(_game));
    }

    [Fact]
    public void AnOfferCancelledByTheOpponentsMove_CountsAsDeclined()
    {
        Begin();
        State();
        Offered(MatchColors.White);
        Assert.True(_game.TryMove(new Square(4, 1), new Square(4, 3)));
        Applied("e2e4");
        Assert.False(_game.WasDrawDeclined);

        Applied("e2e4", "e7e5");

        Assert.Equal("Draw declined\nYour move", OnlineGameTexts.Status(_game));
        Applied("e2e4", "e7e5", "g1f3");
        Assert.False(_game.WasDrawDeclined);
    }

    [Fact]
    public void ADeclineBeforeTheOwnMoveIsConfirmed_StaysSaid()
    {
        Begin();
        State();
        Offered(MatchColors.White);
        Assert.True(_game.TryMove(new Square(4, 1), new Square(4, 3)));

        Declined();
        Applied("e2e4");

        Assert.Equal("Draw declined\nOpponent's move", OnlineGameTexts.Status(_game));
    }

    [Fact]
    public void DecliningTheOpponentsOffer_SaysNothing()
    {
        Begin();
        State();
        Offered(MatchColors.Black);
        Assert.True(_game.CanAnswerDraw);

        Declined();

        Assert.False(_game.WasDrawDeclined);
        Assert.Equal("Your move", OnlineGameTexts.Status(_game));
    }

    [Theory]
    [InlineData(10.0, "Grace 0:10")]
    [InlineData(6.2, "Grace 0:07")]
    [InlineData(0.0, null)]
    public void TheGrace_IsRoundedUpAndGoneAtZero(double seconds, string? expected) =>
        Assert.Equal(expected, OnlineGameTexts.Grace(seconds));

    [Fact]
    public void TheFirstMoveNumber_ComesFromTheStartingPosition()
    {
        Begin();
        Assert.Equal(1, _game.FirstMoveNumber);

        State("4k3/8/8/8/8/8/4P3/4K3 w - - 0 37");
        Assert.Equal(37, _game.FirstMoveNumber);

        _game.Clear();
        Assert.Equal(1, _game.FirstMoveNumber);
    }

    [Theory]
    [InlineData(true, GameResults.White, "You win")]
    [InlineData(true, GameResults.Black, "You lose")]
    [InlineData(false, GameResults.Black, "You win")]
    [InlineData(false, GameResults.White, "You lose")]
    [InlineData(true, GameResults.Draw, "Draw")]
    [InlineData(true, "something_new", "Game over")]
    public void TheTitle_IsSeenFromThePlayer(bool isWhite, string result, string title)
    {
        Begin(isWhite);
        State();
        Over(result, GameOverReasons.Checkmate);

        Assert.Equal(title, OnlineGameTexts.Title(_game));
    }

    [Theory]
    [InlineData(GameOverReasons.Checkmate)]
    [InlineData(GameOverReasons.Stalemate)]
    [InlineData(GameOverReasons.ThreefoldRepetition)]
    [InlineData(GameOverReasons.FiftyMoves)]
    [InlineData(GameOverReasons.InsufficientMaterial)]
    [InlineData(GameOverReasons.Timeout)]
    [InlineData(GameOverReasons.TimeoutInsufficientMaterial)]
    [InlineData(GameOverReasons.Resignation)]
    [InlineData(GameOverReasons.DrawAgreement)]
    [InlineData(GameOverReasons.Abandonment)]
    [InlineData(GameOverReasons.AbandonmentInsufficientMaterial)]
    [InlineData(GameOverReasons.BothDisconnected)]
    public void EveryReason_HasAText(string reason)
    {
        Assert.NotEqual("", OnlineGameTexts.Reason(reason));
    }

    [Fact]
    public void AnUnknownReason_IsLeftOut()
    {
        Begin();
        State();
        Over(GameResults.Draw, "something_new");

        Assert.Equal("Draw\nElo 1184 (-16)", OnlineGameTexts.Status(_game));
    }

    [Theory]
    [InlineData(1200, 1216, "Elo 1216 (+16)")]
    [InlineData(1200, 1184, "Elo 1184 (-16)")]
    [InlineData(1200, 1200, "Elo 1200 (+0)")]
    public void TheElo_ShowsTheNewRatingAndTheChange(int before, int after, string expected) =>
        Assert.Equal(expected, OnlineGameTexts.Elo(new EloChangePayload { Before = before, After = after }));

    [Fact]
    public void TheElo_IsThePlayersOwn()
    {
        Begin(isWhite: false);
        State();
        Assert.Null(_game.MyElo);

        Over(GameResults.Black, GameOverReasons.Checkmate, MatchColors.Black);

        Assert.Equal("You win\nCheckmate\nElo 1216 (+16)", OnlineGameTexts.Status(_game));

        // The next game starts without it.
        Begin();
        Assert.Null(_game.MyElo);
    }

    [Fact]
    public void AnUnratedGame_SaysSo()
    {
        Begin();
        State();

        Over(GameResults.White, GameOverReasons.Checkmate, rated: false);

        Assert.Equal(
            "You win\nCheckmate\nNot rated: your Elo did not change", OnlineGameTexts.Status(_game));
    }
}
