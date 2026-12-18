using Chess.Protocol.Messages;
using Chess.Server.Rating;

namespace Chess.Server.Tests;

/// <summary>
/// The Elo formula, checked against examples worked out by hand (K = 32):
/// E = 1 / (1 + 10^((Rb - Ra) / 400)), R' = round(R + 32 × (S - E)).
/// </summary>
public class EloServiceTests
{
    [Theory]
    [InlineData(1200, 1200, 0.5)]
    [InlineData(1400, 1200, 0.759747)] // 1 / (1 + 10^-0.5) = 1 / 1.316228
    [InlineData(1200, 1400, 0.240253)]
    [InlineData(1200, 1600, 0.090909)] // 1 / (1 + 10^1) = 1 / 11
    public void TheExpectedScore_MatchesTheFormula(int rating, int opponent, double expected)
    {
        Assert.Equal(expected, EloService.ExpectedScore(rating, opponent), precision: 6);
    }

    [Theory]
    // Equal ratings: E = 0.5, so a win is worth 32 × 0.5 = 16 points.
    [InlineData(1200, 1200, GameResults.White, 1216, 1184)]
    [InlineData(1200, 1200, GameResults.Draw, 1200, 1200)]
    [InlineData(1200, 1200, GameResults.Black, 1184, 1216)]
    // 1400 against 1200: E(white) = 0.759747, E(black) = 0.240253.
    // White wins: 32 × 0.240253 = 7.688, so 1407.688 → 1408 and 1192.312 → 1192.
    [InlineData(1400, 1200, GameResults.White, 1408, 1192)]
    // Draw: 32 × (0.5 - 0.759747) = -8.312, so 1391.688 → 1392 and 1208.312 → 1208.
    [InlineData(1400, 1200, GameResults.Draw, 1392, 1208)]
    // Black wins: 32 × 0.759747 = 24.312, so 1375.688 → 1376 and 1224.312 → 1224.
    [InlineData(1400, 1200, GameResults.Black, 1376, 1224)]
    // 1200 against 1600: E(white) = 1/11 = 0.090909.
    // White wins: 32 × 0.909091 = 29.091, so 1229.091 → 1229 and 1570.909 → 1571.
    [InlineData(1200, 1600, GameResults.White, 1229, 1571)]
    // Draw: 32 × (0.5 - 0.090909) = 13.091, so 1213.091 → 1213 and 1586.909 → 1587.
    [InlineData(1200, 1600, GameResults.Draw, 1213, 1587)]
    // Black wins: 32 × 0.090909 = 2.909, so 1197.091 → 1197 and 1602.909 → 1603.
    [InlineData(1200, 1600, GameResults.Black, 1197, 1603)]
    // 1000 against 2000: E(white) = 1 / (1 + 10^2.5) = 0.003152.
    // White wins: 32 × 0.996848 = 31.899, so 1031.899 → 1032 and 1968.101 → 1968.
    [InlineData(1000, 2000, GameResults.White, 1032, 1968)]
    // Black wins: 32 × 0.003152 = 0.101, so 999.899 → 1000 and 2000.101 → 2000: the favourite gains nothing.
    [InlineData(1000, 2000, GameResults.Black, 1000, 2000)]
    public void TheNewRatings_MatchHandComputedExamples(
        int whiteBefore, int blackBefore, string result, int whiteAfter, int blackAfter)
    {
        EloUpdate update = EloService.Update(whiteBefore, blackBefore, result);

        Assert.Equal(whiteAfter, update.WhiteAfter);
        Assert.Equal(blackAfter, update.BlackAfter);
    }

    [Fact]
    public void BothPlayers_AreComputedFromThePreGameRatings()
    {
        // If black were computed against white's new rating (1408), black's expected score would be
        // 1 / (1 + 10^(208/400)) = 0.232, so black would lose 7.42 and end on 1193, not 1192.
        // With the pre-game ratings the two changes are equal and opposite: +8 and -8.
        EloUpdate update = EloService.Update(1400, 1200, GameResults.White);

        Assert.Equal(update.WhiteAfter - 1400, 1200 - update.BlackAfter);
    }

    [Fact]
    public void AnUnknownResult_IsRejected()
    {
        Assert.Throws<ArgumentException>(() => EloService.Update(1200, 1200, "abandoned"));
    }
}
