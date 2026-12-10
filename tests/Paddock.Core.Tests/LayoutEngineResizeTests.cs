using Paddock.Core.Models;
using Paddock.Core.Services;

namespace Paddock.Core.Tests;

public class LayoutEngineResizeTests
{
    private static readonly LayoutBounds Screen = LayoutBounds.FromSize(1920, 1080);
    private readonly LayoutEngine _engine = new();

    [Fact]
    public void DraggingTheRightEdge_ChangesOnlyTheWidth()
    {
        var start = new LayoutBounds(400, 300, 300, 250);

        var result = _engine.Resize(start, ResizeEdges.Right, 55, 999, Screen, snap: false);

        Assert.Equal(new LayoutBounds(400, 300, 355, 250), result);
    }

    [Fact]
    public void DraggingTheTopLeftCorner_KeepsTheBottomRightCornerInPlace()
    {
        var start = new LayoutBounds(400, 300, 300, 250);

        var result = _engine.Resize(start, ResizeEdges.Left | ResizeEdges.Top, -60, 40, Screen, snap: false);

        Assert.Equal(340, result.Left);
        Assert.Equal(340, result.Top);
        Assert.Equal(start.Right, result.Right);
        Assert.Equal(start.Bottom, result.Bottom);
    }

    [Fact]
    public void AnEdge_NeverCrossesTheMinimumSize()
    {
        var start = new LayoutBounds(400, 300, 300, 250);

        var fromRight = _engine.Resize(start, ResizeEdges.Right | ResizeEdges.Bottom, -1000, -1000, Screen, snap: false);
        Assert.Equal(LayoutEngine.MinPaddockWidth, fromRight.Width);
        Assert.Equal(LayoutEngine.MinPaddockHeight, fromRight.Height);
        Assert.Equal(start.Left, fromRight.Left);
        Assert.Equal(start.Top, fromRight.Top);

        var fromLeft = _engine.Resize(start, ResizeEdges.Left | ResizeEdges.Top, 1000, 1000, Screen, snap: false);
        Assert.Equal(LayoutEngine.MinPaddockWidth, fromLeft.Width);
        Assert.Equal(LayoutEngine.MinPaddockHeight, fromLeft.Height);
        Assert.Equal(start.Right, fromLeft.Right);
        Assert.Equal(start.Bottom, fromLeft.Bottom);
    }

    [Fact]
    public void AnEdge_NeverLeavesTheWorkArea()
    {
        var start = new LayoutBounds(400, 300, 300, 250);

        var grown = _engine.Resize(start, ResizeEdges.Right | ResizeEdges.Bottom, 5000, 5000, Screen, snap: false);
        Assert.Equal(Screen.Right, grown.Right);
        Assert.Equal(Screen.Bottom, grown.Bottom);

        var pulled = _engine.Resize(start, ResizeEdges.Left | ResizeEdges.Top, -5000, -5000, Screen, snap: false);
        Assert.Equal(Screen.Left, pulled.Left);
        Assert.Equal(Screen.Top, pulled.Top);
    }

    [Fact]
    public void WorkArea_OnASecondMonitor_IsRespected()
    {
        var second = new LayoutBounds(-1280, 0, 1280, 1024);
        var start = new LayoutBounds(-900, 100, 300, 250);

        var result = _engine.Resize(start, ResizeEdges.Left, -2000, 0, second, snap: false);

        Assert.Equal(-1280, result.Left);
        Assert.Equal(start.Right, result.Right);
    }

    [Fact]
    public void AnEdgeNearTheWorkAreaEdge_SnapsToTheSpacingGap()
    {
        var start = new LayoutBounds(1500, 300, 300, 250);

        // 1800 + 103 = 1903: within reach of 1920 - 12.
        var result = _engine.Resize(start, ResizeEdges.Right, 103, 0, Screen, spacingGap: 12);

        Assert.Equal(1908, result.Right);
    }

    [Fact]
    public void AnEdgeNearANeighbour_StopsAtTheSpacingGap()
    {
        var start = new LayoutBounds(100, 100, 300, 250);
        var neighbour = new LayoutBounds(600, 120, 300, 250);

        // Right edge dragged to 585: the neighbour starts at 600, so settle at 588.
        var result = _engine.Resize(start, ResizeEdges.Right, 185, 0, Screen, [neighbour], spacingGap: 12);

        Assert.Equal(588, result.Right);
    }

    [Fact]
    public void AnEdge_LinesUpWithANeighboursMatchingEdge()
    {
        var start = new LayoutBounds(100, 400, 300, 250);
        var above = new LayoutBounds(100, 100, 420, 250);

        // Right edge dragged to 512: the paddock above ends at 520.
        var result = _engine.Resize(start, ResizeEdges.Right, 112, 0, Screen, [above], spacingGap: 12);

        Assert.Equal(520, result.Right);
    }

    [Fact]
    public void ANeighbourFarAway_DoesNotCatchTheEdge()
    {
        var start = new LayoutBounds(100, 100, 300, 100);
        var farBelow = new LayoutBounds(600, 800, 300, 200);

        var result = _engine.Resize(start, ResizeEdges.Right, 185, 0, Screen, [farBelow], spacingGap: 12);

        Assert.Equal(585, result.Right);
    }

    [Fact]
    public void WithSnappingOff_EdgesGoExactlyWhereTheyAreDragged()
    {
        var start = new LayoutBounds(1500, 300, 300, 250);

        var result = _engine.Resize(start, ResizeEdges.Right, 103, 0, Screen, spacingGap: 12, snap: false);

        Assert.Equal(1903, result.Right);
    }

    [Fact]
    public void SnappingNeverBreaksTheMinimumSize()
    {
        // The work-area stop (12) is within reach, but would make the paddock too narrow… of nothing: it widens it.
        // The neighbour stop to the right of the left edge would squeeze it below the minimum.
        var start = new LayoutBounds(100, 100, 150, 100);
        var neighbour = new LayoutBounds(0, 100, 105, 100); // right edge at 105 → stop at 117

        var result = _engine.Resize(start, ResizeEdges.Left, 12, 0, Screen, [neighbour], spacingGap: 12);

        Assert.True(result.Width >= LayoutEngine.MinPaddockWidth);
        Assert.Equal(250, result.Right);
    }

    [Fact]
    public void ARolledUpHeight_CanBeKept_WhenOnlyTheWidthIsDragged()
    {
        var start = new LayoutBounds(400, 300, 300, 32);

        var result = _engine.Resize(start, ResizeEdges.Right, 40, 0, Screen, snap: false);

        Assert.Equal(32, result.Height);
        Assert.Equal(340, result.Width);
    }
}
