using Chess.Core;
using ChessClient.Net;

namespace Chess.Server.Tests;

public class MoveInputTests
{
    private readonly GameState _game = GameState.NewGame();
    private readonly MoveInput _input = new();

    [Fact]
    public void ClickingAPieceAndThenItsDestinationChoosesTheMove()
    {
        Click("e2");
        Assert.Equal(At("e2"), _input.Selected);

        Assert.True(_input.Press(_game, At("e4")));
        Assert.Equal(At("e2"), _input.Selected);
    }

    [Fact]
    public void ReleasingAfterAClickedMoveDoesNothing()
    {
        Click("e2");
        _input.Press(_game, At("e4"));

        Assert.False(_input.StartDrag());
        Assert.False(_input.Release(_game, At("e4")));
        Assert.Equal(At("e2"), _input.Selected);
    }

    [Fact]
    public void ClickingTheSelectedPieceReleasesItWhenTheButtonGoesUp()
    {
        Click("e2");

        _input.Press(_game, At("e2"));
        Assert.Equal(At("e2"), _input.Selected);

        _input.Release(_game, At("e2"));
        Assert.Null(_input.Selected);
    }

    [Fact]
    public void ClickingAnotherPieceSelectsIt()
    {
        Click("e2");
        Click("d2");

        Assert.Equal(At("d2"), _input.Selected);
    }

    [Theory]
    [InlineData("e5")] // Empty.
    [InlineData("e7")] // The opponent's.
    [InlineData("a1")] // Blocked.
    public void OnlyAPieceThatCanMoveIsSelectedOrDragged(string square)
    {
        Click("e2");
        _input.Press(_game, At(square));

        Assert.Null(_input.Selected);
        Assert.False(_input.StartDrag());
        Assert.False(_input.Release(_game, At("e4")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DroppingOnADestinationChoosesTheMove(bool selectedBefore)
    {
        if (selectedBefore) Click("e2");
        Drag("e2");
        Assert.Equal(At("e2"), _input.Dragged);

        Assert.True(_input.Release(_game, At("e4")));
        Assert.Null(_input.Dragged);
        Assert.Equal(At("e2"), _input.Selected);
    }

    [Theory]
    [InlineData("e5", false)]
    [InlineData("e2", false)]
    [InlineData(null, false)]
    [InlineData("e5", true)]
    [InlineData("e2", true)]
    [InlineData(null, true)]
    public void AfterAnyOtherDropThePieceStaysSelected(string? square, bool selectedBefore)
    {
        if (selectedBefore) Click("e2");
        Drag("e2");

        Assert.False(_input.Release(_game, square == null ? null : At(square)));
        Assert.Null(_input.Dragged);
        Assert.Equal(At("e2"), _input.Selected);
    }

    [Fact]
    public void ClearingDuringADragMakesTheDropDoNothing()
    {
        Drag("e2");
        _input.Clear();

        Assert.Null(_input.Dragged);
        Assert.Null(_input.Selected);
        Assert.False(_input.Release(_game, At("e4")));
    }

    [Fact]
    public void AfterClearingADragPressingItsDestinationDoesNotChooseTheMove()
    {
        Drag("g1");
        _input.Clear();

        Assert.False(_input.Press(_game, At("h3")));
        Assert.Null(_input.Selected);
    }

    [Fact]
    public void AnUpdateKeepsTheDragWhileThePieceCanMove()
    {
        Drag("e2");
        _input.Update(_game);
        Assert.Equal(At("e2"), _input.Dragged);

        _game.TryApply(new Move(At("d2"), At("d4")));
        _input.Update(_game);
        Assert.Null(_input.Dragged);
        Assert.Null(_input.Selected);
    }

    private void Click(string square)
    {
        _input.Press(_game, At(square));
        _input.Release(_game, At(square));
    }

    private void Drag(string square)
    {
        _input.Press(_game, At(square));
        Assert.True(_input.StartDrag());
    }

    private static Square At(string name)
    {
        Assert.True(Square.TryParse(name, out Square square));
        return square;
    }
}
