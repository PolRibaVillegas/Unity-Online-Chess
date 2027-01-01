using Chess.Bots;

namespace Chess.Server.Tests;

/// <summary>
/// A small, short version of the stress test in tools/Chess.Bots. It does not judge speed or memory,
/// because the other tests run at the same time.
/// </summary>
public class StressTests
{
    [Fact]
    public async Task Bots_PlayManyMatches_WithoutErrorsOrLeftovers()
    {
        var options = new StressOptions
        {
            Matches = 5,
            Viewers = 20,
            Duration = TimeSpan.FromSeconds(8),
            MoveDelay = TimeSpan.FromMilliseconds(150),
            CheckSpeedAndMemory = false
        };

        StressStats stats = await StressTest.RunAsync(options, _ => { });

        Assert.True(stats.FailureCount == 0, string.Join("\n", stats.Failures));
        Assert.True(stats.Decided.Count >= options.Matches);
        Assert.True(stats.Moves.Count > 0);
        Assert.True(stats.LockWaits.Count > 0);
        Assert.NotEmpty(stats.WatchedMatches);
    }
}
