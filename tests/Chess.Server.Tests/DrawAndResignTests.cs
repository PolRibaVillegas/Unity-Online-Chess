using Chess.Core;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;

namespace Chess.Server.Tests;

/// <summary>Resignation and draw offers, without connections.</summary>
public class DrawAndResignTests
{
    // Knight moves that never repeat a position often enough to end the game within a few turns.
    private static readonly (string From, string To)[] WhiteMoves =
        { ("g1", "f3"), ("b1", "c3"), ("f3", "g1"), ("c3", "b1"), ("e2", "e4") };

    private static readonly (string From, string To)[] BlackMoves =
        { ("g8", "f6"), ("b8", "c6"), ("f6", "g8"), ("c6", "b8"), ("e7", "e5") };

    private static void White(Match match, int turn) =>
        Assert.Equal(MoveVerdict.Applied,
            match.TryMove(PlayerColor.White, WhiteMoves[turn].From, WhiteMoves[turn].To, null));

    private static void Black(Match match, int turn) =>
        Assert.Equal(MoveVerdict.Applied,
            match.TryMove(PlayerColor.Black, BlackMoves[turn].From, BlackMoves[turn].To, null));

    [Theory]
    [InlineData(PlayerColor.White, "black")]
    [InlineData(PlayerColor.Black, "white")]
    public void Resigning_LosesOnEitherTurn(PlayerColor color, string winner)
    {
        var match = new Match("m");

        Assert.Equal(ActionVerdict.GameEnded, match.Resign(color));

        Assert.Equal(winner, match.Result()?.Result);
        Assert.Equal(GameOverReasons.Resignation, match.Result()?.Reason);
        Assert.Equal(MoveVerdict.Illegal, match.TryMove(PlayerColor.White, "e2", "e4", null));
    }

    [Fact]
    public void Resigning_IsALossEvenIfTheOpponentCannotMate()
    {
        var match = new Match("m", "4k3/8/8/8/8/8/8/QK6 w - - 0 1");

        match.Resign(PlayerColor.White);

        Assert.Equal(GameResults.Black, match.Result()?.Result);
    }

    [Fact]
    public void AnEndedMatch_StopsTheClocks()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        time.Advance(TimeSpan.FromSeconds(15));
        match.Resign(PlayerColor.Black);

        time.Advance(TimeSpan.FromSeconds(1000));

        Assert.False(match.CheckFlag());
        Assert.Equal(295_000, match.Clocks().White.MsLeft);
        Assert.Null(match.TimeUntilFlag());
    }

    [Theory]
    [InlineData(PlayerColor.White, PlayerColor.Black)]
    [InlineData(PlayerColor.Black, PlayerColor.White)]
    public void AnOffer_CanBeAcceptedByTheOtherPlayerOnly(PlayerColor offerer, PlayerColor other)
    {
        var match = new Match("m");
        Assert.Equal(ActionVerdict.DrawOffered, match.OfferDraw(offerer));
        Assert.Equal(ActionVerdict.NoOffer, match.AcceptDraw(offerer));
        Assert.Equal(ActionVerdict.NoOffer, match.DeclineDraw(offerer));

        Assert.Equal(ActionVerdict.GameEnded, match.AcceptDraw(other));

        Assert.Equal(GameResults.Draw, match.Result()?.Result);
        Assert.Equal(GameOverReasons.DrawAgreement, match.Result()?.Reason);
    }

    [Fact]
    public void OfferingBack_AcceptsTheOffer()
    {
        var match = new Match("m");
        match.OfferDraw(PlayerColor.White);

        Assert.Equal(ActionVerdict.GameEnded, match.OfferDraw(PlayerColor.Black));

        Assert.Equal(GameOverReasons.DrawAgreement, match.Result()?.Reason);
    }

    [Fact]
    public void TheOtherPlayersMove_CancelsTheOffer_TheOfferersDoesNot()
    {
        var match = new Match("m");
        match.OfferDraw(PlayerColor.White);
        White(match, 0);
        Assert.Equal(MatchColors.White, match.State().DrawOfferBy);

        Black(match, 0);

        Assert.Null(match.State().DrawOfferBy);
        Assert.Equal(ActionVerdict.NoOffer, match.AcceptDraw(PlayerColor.Black));
    }

    [Fact]
    public void ARefusedMove_KeepsTheOffer()
    {
        var match = new Match("m");
        match.OfferDraw(PlayerColor.Black);

        match.TryMove(PlayerColor.White, "e2", "e5", null);

        Assert.Equal(MatchColors.Black, match.State().DrawOfferBy);
    }

    [Fact]
    public void ASecondOffer_NeedsFiveOwnMoves()
    {
        var match = new Match("m");
        Assert.Equal(ActionVerdict.DrawOffered, match.OfferDraw(PlayerColor.White));
        Assert.Equal(ActionVerdict.OfferNotAllowed, match.OfferDraw(PlayerColor.White));
        match.DeclineDraw(PlayerColor.Black);

        for (int turn = 0; turn < 5; turn++)
        {
            Assert.Equal(ActionVerdict.OfferNotAllowed, match.OfferDraw(PlayerColor.White));
            White(match, turn);
            if (turn < 4) Black(match, turn);
        }

        Assert.Equal(ActionVerdict.DrawOffered, match.OfferDraw(PlayerColor.White));
    }

    [Fact]
    public void TheLimit_IsPerPlayer()
    {
        var match = new Match("m");
        match.OfferDraw(PlayerColor.White);
        match.DeclineDraw(PlayerColor.Black);

        Assert.Equal(ActionVerdict.DrawOffered, match.OfferDraw(PlayerColor.Black));
    }

    [Fact]
    public void AfterTheTimeRanOut_EveryActionReportsIt()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        match.OfferDraw(PlayerColor.White);
        time.AdvanceWithoutTimers(TimeSpan.FromSeconds(311));

        Assert.Equal(ActionVerdict.TimeUp, match.AcceptDraw(PlayerColor.Black));
        Assert.Equal(ActionVerdict.TimeUp, match.DeclineDraw(PlayerColor.Black));
        Assert.Equal(ActionVerdict.TimeUp, match.OfferDraw(PlayerColor.Black));
        Assert.Equal(ActionVerdict.TimeUp, match.Resign(PlayerColor.Black));
        Assert.Equal(GameOverReasons.Timeout, match.Result()?.Reason);
    }
}
