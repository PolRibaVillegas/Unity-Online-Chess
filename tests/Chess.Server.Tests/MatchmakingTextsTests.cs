using Chess.Protocol.Messages;
using ChessClient.Net;

namespace Chess.Server.Tests;

public class MatchmakingTextsTests
{
    private static MatchInfo Match(bool isWhite = true, int incrementSeconds = 0) =>
        new("m1", isWhite, "Opponent", 1337, 300, incrementSeconds);

    [Theory]
    [InlineData(MatchmakingState.Idle, "Find match")]
    [InlineData(MatchmakingState.Searching, "Cancel search")]
    [InlineData(MatchmakingState.InMatch, "Find match")]
    public void ButtonLabel_FollowsTheState(MatchmakingState state, string expected) =>
        Assert.Equal(expected, MatchmakingTexts.ButtonLabel(state));

    [Fact]
    public void Status_WithoutAConnection_SaysSo()
    {
        Assert.Equal(
            MatchmakingTexts.NotConnected,
            MatchmakingTexts.Status(MatchmakingState.Idle, false, TimeSpan.Zero, null));
    }

    [Fact]
    public void Status_WhenIdle_IsReady()
    {
        Assert.Equal(
            MatchmakingTexts.Ready,
            MatchmakingTexts.Status(MatchmakingState.Idle, true, TimeSpan.Zero, null));
    }

    [Theory]
    [InlineData(0.9, "0:00")]
    [InlineData(7.2, "0:07")]
    [InlineData(65.0, "1:05")]
    [InlineData(600.0, "10:00")]
    [InlineData(-5.0, "0:00")]
    public void Elapsed_RoundsDown(double seconds, string expected) =>
        Assert.Equal(expected, MatchmakingTexts.Elapsed(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Status_WhenSearching_ShowsHowLongItHasLasted()
    {
        Assert.Equal(
            "Searching... 1:05",
            MatchmakingTexts.Status(MatchmakingState.Searching, true, TimeSpan.FromSeconds(65.9), null));
    }

    [Theory]
    [InlineData(true, "Match found: you play White against Opponent (Elo 1337), 5:00 each.")]
    [InlineData(false, "Match found: you play Black against Opponent (Elo 1337), 5:00 each.")]
    public void Status_InAMatch_NamesTheColorAndTheOpponent(bool isWhite, string expected) =>
        Assert.Equal(
            expected,
            MatchmakingTexts.Status(MatchmakingState.InMatch, true, TimeSpan.Zero, Match(isWhite)));

    [Fact]
    public void TimeControl_ShowsAnIncrementWhenThereIsOne()
    {
        Assert.Equal("5:00 + 3 s each", MatchmakingTexts.TimeControl(Match(incrementSeconds: 3)));
    }

    [Theory]
    [InlineData(MatchEndCause.ConnectionLost, "Connection lost during the match.")]
    [InlineData(MatchEndCause.NoLongerAvailable, "The match is no longer available.")]
    public void MatchEnded_ExplainsTheCause(MatchEndCause cause, string expected) =>
        Assert.Equal(expected, MatchmakingTexts.MatchEnded(cause));

    [Theory]
    [InlineData(GameResults.White, GameOverReasons.Abandonment,
        "Your last game ended while you were away: White won (Abandonment: did not return in time).")]
    [InlineData(GameResults.Black, GameOverReasons.Resignation,
        "Your last game ended while you were away: Black won (Resignation).")]
    [InlineData(GameResults.Draw, GameOverReasons.BothDisconnected,
        "Your last game ended while you were away: Draw (Both players disconnected).")]
    [InlineData(GameResults.Draw, "something new", "Your last game ended while you were away: Draw.")]
    public void MissedResult_NamesTheWinnerAndTheReason(string result, string reason, string expected) =>
        Assert.Equal(expected, MatchmakingTexts.MissedResult(new GameOverPayload { MatchId = "m1", Result = result, Reason = reason }));
}
