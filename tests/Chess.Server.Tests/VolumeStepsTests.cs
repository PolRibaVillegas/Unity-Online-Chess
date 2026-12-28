using ChessClient.Net;

namespace Chess.Server.Tests;

public class VolumeStepsTests
{
    [Theory]
    [InlineData(0, 0f)]
    [InlineData(1, 1 / 7f)]
    [InlineData(4, 4 / 7f)]
    [InlineData(6, 6 / 7f)]
    [InlineData(7, 1f)]
    // A saved value that makes no sense.
    [InlineData(-3, 0f)]
    [InlineData(20, 1f)]
    public void EachCellIsOneSeventh(int cell, float volume)
    {
        Assert.Equal(volume, VolumeSteps.Volume(cell), 5);
    }
}
