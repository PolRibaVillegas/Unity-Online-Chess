using Chess.Core;
using Chess.Protocol.Messages;
using Chess.Server.Matchmaking;

namespace Chess.Server.Tests;

/// <summary>The rules side of a match, without connections.</summary>
public class MatchTests
{
    private const string PromotionFen = "8/P6k/8/8/8/8/8/K7 w - - 0 1";

    [Fact]
    public void ALegalMove_IsAppliedAndRecorded()
    {
        var match = new Match("m");

        Assert.Equal(MoveVerdict.Applied, match.TryMove(PlayerColor.White, "e2", "e4", null));

        MoveAppliedPayload applied = match.LastMove();
        Assert.Equal(1, applied.Ply);
        Assert.Equal("e2", applied.From);
        Assert.Equal("e4", applied.To);
        Assert.Null(applied.Promotion);
        Assert.Equal(applied.Fen, match.State().Fen);
        Assert.Single(match.State().Moves);
        Assert.Null(match.Result());
    }

    [Theory]
    [InlineData("e2", "e5", null)]
    [InlineData("e7", "e5", null)]
    [InlineData("e3", "e4", null)]
    [InlineData("z9", "e4", null)]
    [InlineData("e2", "e99999999999", null)]
    [InlineData("E2", "E4", null)]
    [InlineData("", "", null)]
    [InlineData(null, null, null)]
    [InlineData("e2", "e4", "queen")]
    [InlineData("e2", "e4", "")]
    public void ABadMove_ChangesNothing(string? from, string? to, string? promotion)
    {
        var match = new Match("m");
        string before = match.State().Fen;

        Assert.Equal(MoveVerdict.Illegal, match.TryMove(PlayerColor.White, from, to, promotion));

        Assert.Equal(before, match.State().Fen);
        Assert.Empty(match.State().Moves);
    }

    [Fact]
    public void TheWrongColor_CannotMove()
    {
        var match = new Match("m");

        Assert.Equal(MoveVerdict.NotYourTurn, match.TryMove(PlayerColor.Black, "e7", "e5", null));
        Assert.Empty(match.State().Moves);
    }

    [Theory]
    [InlineData(null, "queen")]
    [InlineData("queen", "queen")]
    [InlineData("knight", "knight")]
    public void APromotion_UsesTheNamedPieceOrAQueen(string? asked, string expected)
    {
        var match = new Match("m", PromotionFen);

        Assert.Equal(MoveVerdict.Applied, match.TryMove(PlayerColor.White, "a7", "a8", asked));

        Assert.Equal(expected, match.LastMove().Promotion);
        Assert.Equal(expected, Assert.Single(match.State().Moves).Promotion);
    }

    [Theory]
    [InlineData("king")]
    [InlineData("pawn")]
    [InlineData("Queen")]
    [InlineData("q")]
    public void AnImpossiblePromotion_IsIllegal(string promotion)
    {
        var match = new Match("m", PromotionFen);

        Assert.Equal(MoveVerdict.Illegal, match.TryMove(PlayerColor.White, "a7", "a8", promotion));
        Assert.Empty(match.State().Moves);
    }

    [Theory]
    [InlineData("k7/8/1K6/8/8/8/8/7R w - - 0 1", "h1", "h8", "white", "checkmate")]
    [InlineData("7k/8/5K2/8/8/8/8/6Q1 w - - 0 1", "g1", "g6", "draw", "stalemate")]
    [InlineData("7k/8/8/8/8/8/1r6/K7 w - - 0 1", "a1", "b2", "draw", "insufficient_material")]
    [InlineData("7k/8/8/8/8/8/8/KR6 w - - 99 80", "b1", "b2", "draw", "fifty_moves")]
    public void AMoveThatEndsTheGame_GivesTheResult(
        string fen, string from, string to, string result, string reason)
    {
        var match = new Match("m", fen);

        Assert.Equal(MoveVerdict.Applied, match.TryMove(PlayerColor.White, from, to, null));

        GameOverPayload? over = match.Result();
        Assert.NotNull(over);
        Assert.Equal("m", over!.MatchId);
        Assert.Equal(result, over.Result);
        Assert.Equal(reason, over.Reason);
        Assert.Equal(MoveVerdict.Illegal, match.TryMove(PlayerColor.Black, "h8", "g8", null));
    }

    [Fact]
    public void TheThirdRepetition_IsADraw()
    {
        var match = new Match("m");

        for (int i = 0; i < 2; i++)
        {
            Assert.Null(match.Result());
            match.TryMove(PlayerColor.White, "g1", "f3", null);
            match.TryMove(PlayerColor.Black, "g8", "f6", null);
            match.TryMove(PlayerColor.White, "f3", "g1", null);
            match.TryMove(PlayerColor.Black, "f6", "g8", null);
        }

        Assert.Equal("threefold_repetition", match.Result()?.Reason);
        Assert.Equal("draw", match.Result()?.Result);
        Assert.Equal(8, match.State().Moves.Count);
    }

    [Fact]
    public void TheTestStartPosition_IsUsedInDevelopmentOnly()
    {
        MatchSettings development = MatchSettings.Create(PromotionFen, isDevelopment: true);
        MatchSettings production = MatchSettings.Create(PromotionFen, isDevelopment: false);

        Assert.Equal(PromotionFen, development.StartFen);
        Assert.Empty(development.IgnoredKeys);
        Assert.Null(production.StartFen);
        Assert.Equal(MatchSettings.StartFenKey, Assert.Single(production.IgnoredKeys));
        Assert.Null(MatchSettings.Create(null, isDevelopment: true).StartFen);
    }

    [Theory]
    [InlineData("not a position")]
    [InlineData("k6R/8/1K6/8/8/8/8/8 b - - 0 1")]
    public void AnUnusableTestPosition_IsRefused(string fen)
    {
        Assert.Throws<InvalidOperationException>(() => MatchSettings.Create(fen, isDevelopment: true));
    }
}
