using Chess.Core;
using ChessClient.Net;

namespace Chess.Server.Tests;

public class MoveSoundsTests
{
    private const string Basic = "Default/move Default/capture Default/check Default/checkmate";

    // Every combination, so that the chosen name is the full one.
    private static readonly string Complete = string.Join(" ",
        from action in new[]
        {
            "move", "capture", "move-promotion", "capture-promotion", "castle", "long-castle", "en-passant"
        }
        from ending in new[] { "", "-check", "-checkmate" }
        select "Default/" + action + ending);

    [Theory]
    [InlineData("4k3/8/8/8/8/8/8/R3K3 w - - 0 1", "a1a2", "move")]
    [InlineData("4k3/8/8/8/8/8/8/R3K3 w - - 0 1", "a1a8", "move-check")]
    [InlineData("4k3/7R/8/8/8/8/8/R3K3 w - - 0 1", "a1a8", "move-checkmate")]
    [InlineData("4k3/8/8/8/8/8/p7/R3K3 w - - 0 1", "a1a2", "capture")]
    [InlineData("n3k3/8/8/8/8/8/8/R3K3 w - - 0 1", "a1a8", "capture-check")]
    [InlineData("n3k3/7R/8/8/8/8/8/R3K3 w - - 0 1", "a1a8", "capture-checkmate")]
    [InlineData("8/P6k/8/8/8/8/8/4K3 w - - 0 1", "a7a8", "move-promotion")]
    [InlineData("4k3/P7/8/8/8/8/8/4K3 w - - 0 1", "a7a8", "move-promotion-check")]
    [InlineData("4k3/P6R/8/8/8/8/8/4K3 w - - 0 1", "a7a8", "move-promotion-checkmate")]
    [InlineData("1n6/P6k/8/8/8/8/8/4K3 w - - 0 1", "a7b8", "capture-promotion")]
    [InlineData("1n2k3/P7/8/8/8/8/8/4K3 w - - 0 1", "a7b8", "capture-promotion-check")]
    [InlineData("1n2k3/P6R/8/8/8/8/8/4K3 w - - 0 1", "a7b8", "capture-promotion-checkmate")]
    [InlineData("k7/8/8/8/8/8/8/4K2R w K - 0 1", "e1g1", "castle")]
    [InlineData("5k2/8/8/8/8/8/8/4K2R w K - 0 1", "e1g1", "castle-check")]
    [InlineData("7k/8/8/8/8/8/8/R3K3 w Q - 0 1", "e1c1", "long-castle")]
    [InlineData("3k4/8/8/8/8/8/8/R3K3 w Q - 0 1", "e1c1", "long-castle-check")]
    [InlineData("7k/8/8/3pP3/8/8/8/4K3 w - d6 0 1", "e5d6", "en-passant")]
    [InlineData("8/4k3/8/3pP3/8/8/8/4K3 w - d6 0 1", "e5d6", "en-passant-check")]
    public void EveryKindOfMoveHasItsName(string fen, string move, string expected)
    {
        Assert.Equal("Default/" + expected, Choose(fen, move, Complete));
    }

    [Theory]
    [InlineData("4k3/8/8/8/8/8/8/R3K3 w - - 0 1", "a1a8", "Default/move Default/check")]
    [InlineData("n3k3/7R/8/8/8/8/8/R3K3 w - - 0 1", "a1a8", "Default/capture Default/checkmate")]
    [InlineData("4k3/P7/8/8/8/8/8/4K3 w - - 0 1", "a7a8", "Default/move Default/check")]
    [InlineData("7k/8/8/8/8/8/8/R3K3 w Q - 0 1", "e1c1", "Default/move")]
    [InlineData("8/4k3/8/3pP3/8/8/8/4K3 w - d6 0 1", "e5d6", "Default/capture Default/check")]
    public void FourSoundsAreEnoughForEveryMove(string fen, string move, string expected)
    {
        Assert.Equal(expected, Choose(fen, move, Basic));
    }

    [Theory]
    [InlineData("Default/promotion", "Default/capture Default/promotion Default/check")]
    [InlineData("Default/promotion Default/capture-check", "Default/capture-check Default/promotion")]
    [InlineData("Default/promotion Default/capture-check Default/capture-promotion",
        "Default/capture-promotion Default/check")]
    [InlineData("Default/capture-promotion-check", "Default/capture-promotion-check")]
    // The sounds of the piece go before those for several parts at once.
    [InlineData("Default/capture-check pawn/capture", "pawn/capture Default/check")]
    [InlineData("Default/capture-promotion-check pawn/check", "Default/capture pawn/check")]
    [InlineData("Default/capture-promotion pawn/check", "Default/capture-promotion pawn/check")]
    [InlineData("pawn/capture pawn/capture-promotion-check", "pawn/capture-promotion-check")]
    // Those of another piece do not count.
    [InlineData("knight/capture knight/check", "Default/capture Default/check")]
    public void TheMostCompleteSoundIsUsed(string more, string expected)
    {
        Assert.Equal(expected, Choose("1n2k3/P7/8/8/8/8/8/4K3 w - - 0 1", "a7b8", Basic + " " + more));
    }

    [Theory]
    [InlineData("Default/castle", "Default/castle Default/check")]
    [InlineData("Default/castle-check", "Default/castle-check")]
    [InlineData("Default/castle Default/long-castle", "Default/long-castle Default/check")]
    public void ALongCastleUsesTheOneOfTheCastle(string more, string expected)
    {
        Assert.Equal(expected, Choose("3k4/8/8/8/8/8/8/R3K3 w Q - 0 1", "e1c1", Basic + " " + more));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("Default/check", "Default/check")]
    [InlineData("Default/move", "Default/move")]
    public void WhatHasNoSoundIsSilent(string sounds, string expected)
    {
        Assert.Equal(expected, Choose("4k3/7R/8/8/8/8/8/R3K3 w - - 0 1", "a1a8", sounds));
    }

    [Fact]
    public void APlainMoveUsesThePieceAndThenTheDefault()
    {
        Func<string, string, bool> exists = Exists("Default/move knight/move");

        Assert.Equal("knight/move", string.Join(" ", MoveSounds.ChoosePlain("knight", exists)));
        Assert.Equal("Default/move", string.Join(" ", MoveSounds.ChoosePlain("pawn", exists)));
        Assert.Equal("Default/move", string.Join(" ", MoveSounds.ChoosePlain(null, exists)));
    }

    [Theory]
    [InlineData("move", "move")]
    [InlineData("move-1", "move")]
    [InlineData("Capture-Check-12", "capture-check")]
    [InlineData("long-castle", "long-castle")]
    public void ANumberAtTheEndIsAnotherVersion(string file, string sound)
    {
        Assert.Equal(sound, MoveSounds.NameOf(file));
    }

    [Fact]
    public void TheLowTimeAlarmRingsOnce()
    {
        var alarm = new LowTimeAlarm();

        Assert.False(alarm.Rings(300));
        Assert.False(alarm.Rings(30.1));
        Assert.True(alarm.Rings(30));
        Assert.False(alarm.Rings(29));
        Assert.False(alarm.Rings(40));
        Assert.False(alarm.Rings(10));
    }

    [Fact]
    public void TheLowTimeAlarmIsSilentForAShortGame()
    {
        var alarm = new LowTimeAlarm();

        Assert.False(alarm.Rings(10));
        Assert.False(alarm.Rings(5));
    }

    private static string Choose(string fen, string move, string sounds)
    {
        GameState game = GameState.FromFen(fen);
        Assert.True(game.TryApply(new Move(Square.Parse(move[..2]), Square.Parse(move[2..]))));
        return string.Join(" ", MoveSounds.Choose(game, Exists(sounds)));
    }

    private static Func<string, string, bool> Exists(string sounds)
    {
        var files = new HashSet<string>(sounds.Split(' '));
        return (folder, name) => files.Contains(folder + "/" + name);
    }
}
