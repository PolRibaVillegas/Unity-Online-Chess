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
    [InlineData(MatchEndCause.ServerRestarted,
        "The server restarted, so your match was cancelled. Your Elo has not changed.")]
    public void MatchEnded_ExplainsTheCause(MatchEndCause cause, string expected) =>
        Assert.Equal(expected, MatchmakingTexts.MatchEnded(cause));

    [Theory]
    [InlineData(MatchColors.Black, GameResults.White, GameOverReasons.Abandonment,
        "you lost (Abandonment: did not return in time). Elo 1184 (-16).")]
    [InlineData(MatchColors.White, GameResults.White, GameOverReasons.Resignation, "you won (Resignation). Elo 1216 (+16).")]
    [InlineData(MatchColors.White, GameResults.Black, GameOverReasons.Timeout, "you lost (Time ran out). Elo 1216 (+16).")]
    [InlineData(MatchColors.Black, GameResults.Black, GameOverReasons.Checkmate, "you won (Checkmate). Elo 1184 (-16).")]
    [InlineData(MatchColors.White, GameResults.Draw, "something new", "draw. Elo 1216 (+16).")]
    [InlineData(MatchColors.White, "something new", "something new", "it is over. Elo 1216 (+16).")]
    public void MissedResult_IsSeenFromThePlayer(string color, string result, string reason, string expected)
    {
        // The ratings only show which side is picked; they do not follow from the result.
        var over = new GameOverPayload
        {
            MatchId = "m1",
            Color = color,
            Result = result,
            Reason = reason,
            Elo = new EloChangesPayload
            {
                White = new EloChangePayload { Before = 1200, After = 1216 },
                Black = new EloChangePayload { Before = 1200, After = 1184 }
            }
        };

        Assert.Equal("Your last game ended while you were away: " + expected, MatchmakingTexts.MissedResult(over));
    }

    [Fact]
    public void AMissedResultThatWasNotRated_SaysSo() =>
        Assert.Equal(
            "Your last game ended while you were away: draw (Both players disconnected). " +
            "Not rated: your Elo did not change.",
            MatchmakingTexts.MissedResult(new GameOverPayload
            {
                MatchId = "m1",
                Color = MatchColors.White,
                Result = GameResults.Draw,
                Reason = GameOverReasons.BothDisconnected
            }));
}
