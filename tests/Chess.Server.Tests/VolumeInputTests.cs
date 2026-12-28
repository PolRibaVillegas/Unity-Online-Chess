using ChessClient.Net;

namespace Chess.Server.Tests;

public class VolumeInputTests
{
    private readonly VolumeInput _input = new(7);

    [Fact]
    public void ClickingTheRookAndThenACellMovesIt()
    {
        Assert.False(_input.Press(7));
        Assert.False(_input.Release(7));
        Assert.True(_input.IsSelected);
        Assert.Equal(7, _input.Cell);

        Assert.True(_input.Press(2));
        Assert.Equal(2, _input.Cell);
        Assert.False(_input.IsSelected);
        // The button that chose the cell goes up.
        Assert.False(_input.StartDrag());
        Assert.False(_input.Release(4));
        Assert.Equal(2, _input.Cell);
    }

    [Fact]
    public void ACellDoesNothingUntilTheRookIsSelected()
    {
        Assert.False(_input.Press(2));
        Assert.False(_input.StartDrag());
        Assert.False(_input.Release(3));

        Assert.Equal(7, _input.Cell);
        Assert.False(_input.IsSelected);
    }

    [Fact]
    public void ClickingTheRookAgainReleasesIt()
    {
        _input.Press(7);
        _input.Release(7);
        _input.Press(7);
        _input.Release(7);

        Assert.False(_input.IsSelected);
    }

    [Fact]
    public void DraggingTheRookMovesItWhereItIsDropped()
    {
        _input.Press(7);
        Assert.True(_input.StartDrag());
        Assert.True(_input.IsDragged);
        Assert.True(_input.IsSelected);
        Assert.Equal(7, _input.Cell);

        Assert.True(_input.Release(3));
        Assert.Equal(3, _input.Cell);
        Assert.False(_input.IsDragged);
        Assert.False(_input.IsSelected);
    }

    [Fact]
    public void DroppedWhereItWasItStaysSelected()
    {
        _input.Press(7);
        _input.StartDrag();

        Assert.False(_input.Release(7));
        Assert.True(_input.IsSelected);
        Assert.False(_input.IsDragged);
    }

    [Fact]
    public void ACancelledDragMovesNothing()
    {
        _input.Press(7);
        _input.StartDrag();
        _input.Clear();

        Assert.False(_input.Release(3));
        Assert.Equal(7, _input.Cell);
        Assert.False(_input.IsSelected);
    }
}
