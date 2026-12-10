using Paddock.Core.Services;

namespace Paddock.Core.Tests;

public class IconSelectionTests
{
    private static readonly string[] Items = ["a", "b", "c", "d", "e", "f", "g"];

    [Fact]
    public void Click_SelectsOnlyThatItem()
    {
        var selection = new IconSelection();
        selection.Click(Items, "b");

        Assert.True(selection.Click(Items, "d"));

        Assert.Equal(["d"], selection.InOrder(Items));
        Assert.Equal("d", selection.Focus);
    }

    [Fact]
    public void Click_OnTheOnlySelectedItem_ChangesNothing()
    {
        var selection = new IconSelection();
        selection.Click(Items, "b");

        Assert.False(selection.Click(Items, "B"));
        Assert.True(selection.IsSelected("b"));
    }

    [Fact]
    public void CtrlClick_AddsAndRemoves()
    {
        var selection = new IconSelection();
        selection.Click(Items, "b");
        selection.Click(Items, "e", ctrl: true);
        selection.Click(Items, "c", ctrl: true);

        Assert.Equal(["b", "c", "e"], selection.InOrder(Items));

        selection.Click(Items, "b", ctrl: true);

        Assert.Equal(["c", "e"], selection.InOrder(Items));
    }

    [Fact]
    public void ShiftClick_SelectsTheRunFromTheAnchor_InEitherDirection()
    {
        var selection = new IconSelection();
        selection.Click(Items, "d");

        selection.Click(Items, "f", shift: true);
        Assert.Equal(["d", "e", "f"], selection.InOrder(Items));

        // The anchor stays where the run started.
        selection.Click(Items, "b", shift: true);
        Assert.Equal(["b", "c", "d"], selection.InOrder(Items));
        Assert.Equal("d", selection.Anchor);
    }

    [Fact]
    public void CtrlShiftClick_AddsTheRunToTheSelection()
    {
        var selection = new IconSelection();
        selection.Click(Items, "a");
        selection.Click(Items, "d", ctrl: true);
        selection.Click(Items, "f", ctrl: true, shift: true);

        Assert.Equal(["a", "d", "e", "f"], selection.InOrder(Items));
    }

    [Fact]
    public void ShiftClick_WithNothingSelected_SelectsJustThatItem()
    {
        var selection = new IconSelection();

        selection.Click(Items, "c", shift: true);

        Assert.Equal(["c"], selection.InOrder(Items));
        Assert.Equal("c", selection.Anchor);
    }

    [Fact]
    public void SelectAll_ThenClear()
    {
        var selection = new IconSelection();

        Assert.True(selection.SelectAll(Items));
        Assert.Equal(Items.Length, selection.Count);
        Assert.False(selection.SelectAll(Items));

        Assert.True(selection.Clear());
        Assert.Equal(0, selection.Count);
        Assert.False(selection.Clear());
    }

    [Fact]
    public void Retain_DropsItemsThatLeftThePaddock()
    {
        var selection = new IconSelection();
        selection.Click(Items, "b");
        selection.Click(Items, "c", ctrl: true);

        Assert.True(selection.Retain(["a", "b", "d"]));

        Assert.Equal(["b"], selection.InOrder(Items));
        Assert.Null(selection.Focus);
        Assert.False(selection.Retain(["a", "b", "d"]));
    }

    [Fact]
    public void Move_WithNothingFocused_StartsAtTheFirstItem()
    {
        var selection = new IconSelection();

        Assert.Equal("a", selection.Move(Items, 3, SelectionMove.Right));
        Assert.Equal(["a"], selection.InOrder(Items));
    }

    [Theory]
    [InlineData("b", SelectionMove.Right, "c")]
    [InlineData("b", SelectionMove.Left, "a")]
    [InlineData("b", SelectionMove.Down, "e")]
    [InlineData("e", SelectionMove.Up, "b")]
    [InlineData("a", SelectionMove.Left, "a")]
    [InlineData("b", SelectionMove.Up, "b")]
    [InlineData("g", SelectionMove.Right, "g")]
    [InlineData("g", SelectionMove.Down, "g")]
    [InlineData("e", SelectionMove.Down, "g")] // the last row is short: land on its last item
    [InlineData("d", SelectionMove.First, "a")]
    [InlineData("d", SelectionMove.Last, "g")]
    public void Move_WalksAGridThreeWide(string from, SelectionMove move, string expected)
    {
        // a b c
        // d e f
        // g
        var selection = new IconSelection();
        selection.Click(Items, from);

        Assert.Equal(expected, selection.Move(Items, 3, move));
        Assert.Equal([expected], selection.InOrder(Items));
    }

    [Fact]
    public void Move_WithShift_ExtendsFromTheAnchor()
    {
        var selection = new IconSelection();
        selection.Click(Items, "b");

        selection.Move(Items, 3, SelectionMove.Right, extend: true);
        selection.Move(Items, 3, SelectionMove.Down, extend: true);

        Assert.Equal(["b", "c", "d", "e", "f"], selection.InOrder(Items));

        selection.Move(Items, 3, SelectionMove.Up, extend: true);

        Assert.Equal(["b", "c"], selection.InOrder(Items));
    }

    [Fact]
    public void Move_InAnEmptyPaddock_DoesNothing()
    {
        var selection = new IconSelection();

        Assert.Null(selection.Move([], 3, SelectionMove.Down));
        Assert.Equal(0, selection.Count);
    }
}
