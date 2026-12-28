using ChessClient.Net;

namespace Chess.Server.Tests;

public class VolumeStepsTests
{
    [Theory]
    [InlineData(0, 0f, "Muted")]
    [InlineData(1, 1 / 7f, "14%")]
    [InlineData(4, 4 / 7f, "57%")]
    [InlineData(6, 6 / 7f, "86%")]
    [InlineData(7, 1f, "100%")]
    // A saved value that makes no sense.
    [InlineData(-3, 0f, "Muted")]
    [InlineData(20, 1f, "100%")]
    public void EachCellIsOneSeventh(int cell, float volume, string text)
    {
        Assert.Equal(volume, VolumeSteps.Volume(cell), 5);
        Assert.Equal(text, VolumeSteps.Describe(cell));
    }
}
