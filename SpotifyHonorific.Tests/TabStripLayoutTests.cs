using FluentAssertions;
using SpotifyHonorific.Utils;

namespace SpotifyHonorific.Tests;

public class TabStripLayoutTests
{
    private const float Gap = 4;

    [Fact]
    public void TabRestingInItsSlot_DoesNotSwap()
    {
        float[] widths = [50, 50, 50];

        TabStripLayout.SwapTarget(widths, 1, 54, Gap).Should().Be(TabStripLayout.NoSwap);
    }

    [Fact]
    public void LeftEdgePassingLeftNeighbourMidpoint_SwapsLeft()
    {
        float[] widths = [50, 50, 50];

        TabStripLayout.SwapTarget(widths, 1, 24, Gap).Should().Be(0);
    }

    [Fact]
    public void RightEdgePassingRightNeighbourMidpoint_SwapsRight()
    {
        float[] widths = [50, 50, 50];

        TabStripLayout.SwapTarget(widths, 1, 84, Gap).Should().Be(2);
    }

    [Fact]
    public void WideTabPinnedAtStripStart_StillSwapsPastNarrowNeighbour()
    {
        float[] widths = [40, 120];

        TabStripLayout.SwapTarget(widths, 1, 0, Gap).Should().Be(0);
    }

    [Fact]
    public void AfterSwapping_SamePositionDoesNotSwapBack()
    {
        float[] widths = [50, 120];
        const float draggedLeft = 24;
        TabStripLayout.SwapTarget(widths, 1, draggedLeft, Gap).Should().Be(0);

        float[] swapped = [120, 50];

        TabStripLayout.SwapTarget(swapped, 0, draggedLeft, Gap).Should().Be(TabStripLayout.NoSwap);
    }

    [Fact]
    public void ShrinkToFit_TabsThatFit_AreLeftAlone()
    {
        float[] widths = [50, 50];

        TabStripLayout.ShrinkToFit(widths, 104, Gap).Should().BeFalse();
        widths.Should().Equal(50, 50);
    }

    [Fact]
    public void ShrinkToFit_TabsThatOverflow_ScaleDownToFillTheStrip()
    {
        float[] widths = [100, 200];

        TabStripLayout.ShrinkToFit(widths, 154, Gap).Should().BeTrue();
        widths.Should().Equal(50, 100);
    }

    [Fact]
    public void EndTabs_NeverSwapOutOfRange()
    {
        float[] widths = [50, 50];

        TabStripLayout.SwapTarget(widths, 0, -500, Gap).Should().Be(TabStripLayout.NoSwap);
        TabStripLayout.SwapTarget(widths, 1, 500, Gap).Should().Be(TabStripLayout.NoSwap);
    }
}
