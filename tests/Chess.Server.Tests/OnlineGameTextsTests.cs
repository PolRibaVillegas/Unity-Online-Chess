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

    private void Over(string result, string reason) =>
        Receive(MessageTypes.GameOver, null, new GameOverPayload
        {
            MatchId = "m1", Result = result, Reason = reason, Clocks = Clocks()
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
        Assert.Equal("You lose\nResignation", OnlineGameTexts.Status(_game));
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
    public void EveryReason_HasAText(string reason)
    {
        Assert.NotEqual("", OnlineGameTexts.Reason(reason));
    }

    [Fact]
    public void AnUnknownReason_LeavesOnlyTheTitle()
    {
        Begin();
        State();
        Over(GameResults.Draw, "something_new");

        Assert.Equal("Draw", OnlineGameTexts.Status(_game));
    }
}
