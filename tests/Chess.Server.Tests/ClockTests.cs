using Chess.Core;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;

namespace Chess.Server.Tests;

/// <summary>The clocks of a match, with time that the test moves.</summary>
public class ClockTests
{
    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);

    private static void AssertClock(PlayerClockPayload clock, long msLeft, long graceMsLeft)
    {
        Assert.Equal(msLeft, clock.MsLeft);
        Assert.Equal(graceMsLeft, clock.GraceMsLeft);
    }

    [Fact]
    public void ANewMatch_HasFullClocksAndGrace()
    {
        var match = new Match("m", time: new FakeTime());

        ClocksPayload clocks = match.Clocks();

        AssertClock(clocks.White, 300_000, 10_000);
        AssertClock(clocks.Black, 300_000, 10_000);
        Assert.Equal(Seconds(310), match.TimeUntilFlag());
    }

    [Theory]
    [InlineData(4, 300_000, 6_000)]
    [InlineData(10, 300_000, 0)]
    [InlineData(25, 285_000, 0)]
    public void TheGrace_IsUsedBeforeTheMainTime(int elapsed, long msLeft, long graceMsLeft)
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);

        time.Advance(Seconds(elapsed));

        AssertClock(match.Clocks().White, msLeft, graceMsLeft);
        AssertClock(match.Clocks().Black, 300_000, 10_000);
    }

    [Fact]
    public void EachMove_KeepsWhatItsPlayerHadLeft()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        time.Advance(Seconds(15));
        match.TryMove(PlayerColor.White, "e2", "e4", null);
        time.Advance(Seconds(3));

        // A pause is not charged to anybody, and a refused move leaves no trace.
        match.Pause(time.GetTimestamp());
        time.Advance(Seconds(25));
        match.Resume(time.GetTimestamp());
        match.TryMove(PlayerColor.Black, "e7", "e4", null);
        time.Advance(Seconds(9));
        match.TryMove(PlayerColor.Black, "e7", "e5", null);

        Assert.Equal(new long?[] { 295_000, 298_000 }, match.State().Moves.Select(move => move.MsLeft));
    }

    [Fact]
    public void Abandoning_GivesTheOtherPlayerTheWinAndStopsTheClocksAtThatMoment()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        long at = time.GetTimestamp() + Seconds(25).Ticks;
        time.Advance(Seconds(40));

        Assert.Equal(ActionVerdict.GameEnded, match.Abandon(PlayerColor.White, at));

        GameOverPayload over = match.Result()!;
        Assert.Equal(GameResults.Black, over.Result);
        Assert.Equal(GameOverReasons.Abandonment, over.Reason);
        AssertClock(over.Clocks.White, 285_000, 0);
        Assert.Null(match.TimeUntilFlag());
    }

    [Theory]
    // White has a king and a rook, Black only a king.
    [InlineData(PlayerColor.Black, GameResults.White, GameOverReasons.Abandonment)]
    [InlineData(PlayerColor.White, GameResults.Draw, GameOverReasons.AbandonmentInsufficientMaterial)]
    public void Abandoning_IsADrawWhenThePlayerWhoStayedCannotCheckmate(
        PlayerColor leaver, string result, string reason)
    {
        var time = new FakeTime();
        var match = new Match("m", "k7/8/1K6/8/8/8/8/7R w - - 0 1", time);

        Assert.Equal(ActionVerdict.GameEnded, match.Abandon(leaver, time.GetTimestamp()));

        GameOverPayload over = match.Result()!;
        Assert.Equal(result, over.Result);
        Assert.Equal(reason, over.Reason);
    }

    [Fact]
    public void PausedClocks_DoNotMoveAndResumeWhereTheyStopped()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        time.Advance(Seconds(4));

        match.Pause(time.GetTimestamp());
        time.Advance(Seconds(100));

        AssertClock(match.Clocks().White, 300_000, 6_000);
        Assert.Null(match.TimeUntilFlag());
        Assert.False(match.CheckFlag());
        Assert.Equal(MoveVerdict.Illegal, match.TryMove(PlayerColor.White, "e2", "e4", null));

        match.Resume(time.GetTimestamp());
        time.Advance(Seconds(10));

        AssertClock(match.Clocks().White, 296_000, 0);
        Assert.Equal(Seconds(296), match.TimeUntilFlag());
    }

    [Fact]
    public void AMoveAfterAResume_UsesThePausedGraceFirst()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        time.Advance(Seconds(4));
        match.Pause(time.GetTimestamp());
        time.Advance(Seconds(50));
        match.Resume(time.GetTimestamp());
        time.Advance(Seconds(3));

        Assert.Equal(MoveVerdict.Applied, match.TryMove(PlayerColor.White, "e2", "e4", null));

        AssertClock(match.Clocks().White, 300_000, 0);
        AssertClock(match.Clocks().Black, 300_000, 10_000);
    }

    [Fact]
    public void AfterAResume_TheFlagFallsWhenTheRestIsUsed()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time, initialSeconds: 20);
        time.Advance(Seconds(15));
        match.Pause(time.GetTimestamp());
        time.Advance(Seconds(100));
        match.Resume(time.GetTimestamp());

        time.Advance(Seconds(15) - TimeSpan.FromMilliseconds(1));
        Assert.False(match.CheckFlag());
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(match.CheckFlag());
    }

    [Fact]
    public void PauseAfterTheEndAndResumeWithoutAPause_ChangeNothing()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        match.Resume(time.GetTimestamp());
        time.Advance(Seconds(12));
        AssertClock(match.Clocks().White, 298_000, 0);

        match.Resign(PlayerColor.White);
        match.Pause(time.GetTimestamp());
        time.Advance(Seconds(30));

        AssertClock(match.Result()!.Clocks.White, 298_000, 0);
    }

    [Fact]
    public void BothDisconnected_IsADrawWithTheClocksAsTheyWerePaused()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        time.Advance(Seconds(30));
        match.Pause(time.GetTimestamp());
        time.Advance(Seconds(30));

        Assert.Equal(ActionVerdict.GameEnded, match.EndBothDisconnected(time.GetTimestamp()));

        GameOverPayload over = match.Result()!;
        Assert.Equal(GameResults.Draw, over.Result);
        Assert.Equal(GameOverReasons.BothDisconnected, over.Reason);
        AssertClock(over.Clocks.White, 280_000, 0);
    }

    [Fact]
    public void Abandoning_AfterTheFlagFell_IsATimeout()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time, initialSeconds: 20);
        time.Advance(Seconds(60));

        Assert.Equal(ActionVerdict.TimeUp, match.Abandon(PlayerColor.White, time.GetTimestamp()));

        Assert.Equal(GameOverReasons.Timeout, match.Result()!.Reason);
    }

    [Fact]
    public void AMove_ChargesTheMoverAndStartsTheOtherClock()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        time.Advance(Seconds(12));
        match.TryMove(PlayerColor.White, "e2", "e4", null);

        time.Advance(Seconds(3));

        AssertClock(match.Clocks().White, 298_000, 0);
        AssertClock(match.Clocks().Black, 300_000, 7_000);
    }

    [Fact]
    public void UnusedGrace_IsNotKept()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        match.TryMove(PlayerColor.White, "e2", "e4", null);
        match.TryMove(PlayerColor.Black, "e7", "e5", null);

        time.Advance(Seconds(5));

        AssertClock(match.Clocks().White, 295_000, 0);
        AssertClock(match.Clocks().Black, 300_000, 0);
    }

    [Fact]
    public void ARefusedMove_DoesNotStopTheClock()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        time.Advance(Seconds(15));

        match.TryMove(PlayerColor.White, "e2", "e5", null);
        time.Advance(Seconds(5));

        AssertClock(match.Clocks().White, 290_000, 0);
    }

    [Fact]
    public void TheFlag_FallsExactlyWhenTheTimeIsGone()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time);
        time.Advance(Seconds(310) - TimeSpan.FromMilliseconds(1));
        Assert.False(match.CheckFlag());
        Assert.Null(match.Result());

        time.Advance(TimeSpan.FromMilliseconds(1));

        Assert.True(match.CheckFlag());
        GameOverPayload? over = match.Result();
        Assert.Equal(GameResults.Black, over?.Result);
        Assert.Equal(GameOverReasons.Timeout, over?.Reason);
        AssertClock(over!.Clocks.White, 0, 0);
        Assert.Null(match.TimeUntilFlag());
    }

    [Fact]
    public void AMoveAfterTheTimeRanOut_IsNotApplied()
    {
        var time = new FakeTime();
        var match = new Match("m", time: time, initialSeconds: 20);
        time.Advance(Seconds(31));

        Assert.Equal(MoveVerdict.TimeUp, match.TryMove(PlayerColor.White, "e2", "e4", null));

        Assert.Empty(match.State().Moves);
        Assert.Equal(GameOverReasons.Timeout, match.Result()?.Reason);
    }

    [Theory]
    // Black has only the king: white's flag fall is a draw.
    [InlineData("4k3/8/8/8/8/8/8/QK6 w - - 0 1", "draw", "timeout_insufficient_material")]
    // Black has a rook and can mate.
    [InlineData("4k2r/8/8/8/8/8/8/QK6 w - - 0 1", "black", "timeout")]
    // Black's flag falls and white can mate.
    [InlineData("4k3/8/8/8/8/8/8/QK6 b - - 0 1", "white", "timeout")]
    public void ATimeout_IsADrawIfTheOpponentCannotMate(string fen, string result, string reason)
    {
        var time = new FakeTime();
        var match = new Match("m", fen, time, initialSeconds: 20);
        time.Advance(Seconds(30));

        Assert.True(match.CheckFlag());

        Assert.Equal(result, match.Result()?.Result);
        Assert.Equal(reason, match.Result()?.Reason);
    }

    [Fact]
    public void AFinishedGame_StopsTheClocks()
    {
        var time = new FakeTime();
        var match = new Match("m", "k7/8/1K6/8/8/8/8/7R w - - 0 1", time);
        match.TryMove(PlayerColor.White, "h1", "h8", null);

        time.Advance(Seconds(1000));

        Assert.False(match.CheckFlag());
        Assert.Equal(GameOverReasons.Checkmate, match.Result()?.Reason);
        AssertClock(match.Clocks().Black, 300_000, 10_000);
    }

    [Fact]
    public void TheTestTime_IsUsedInDevelopmentOnly()
    {
        MatchSettings development = MatchSettings.Create(null, isDevelopment: true, "10");
        MatchSettings production = MatchSettings.Create(null, isDevelopment: false, "10");

        Assert.Equal(10, development.InitialSeconds);
        Assert.Equal(300, production.InitialSeconds);
        Assert.Equal(MatchSettings.InitialSecondsKey, Assert.Single(production.IgnoredKeys));
        Assert.Equal(300, MatchSettings.Create(null, isDevelopment: true).InitialSeconds);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("3601")]
    [InlineData("1.5")]
    [InlineData("ten")]
    public void AnUnusableTestTime_IsRefused(string seconds)
    {
        Assert.Throws<InvalidOperationException>(
            () => MatchSettings.Create(null, isDevelopment: true, seconds));
    }
}
