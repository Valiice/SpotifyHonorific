using System;

namespace SpotifyHonorific.Utils;

public static class TabStripLayout
{
    public const int NoSwap = -1;

    public static bool ShrinkToFit(Span<float> widths, float available, float gap)
    {
        var gaps = gap * (widths.Length - 1);
        var total = 0f;
        foreach (var width in widths)
        {
            total += width;
        }

        if (total + gaps <= available) return false;

        var scale = Math.Max(0, available - gaps) / total;
        for (var i = 0; i < widths.Length; i++)
        {
            widths[i] *= scale;
        }
        return true;
    }

    // A tab swaps once its leading edge passes the neighbour's midpoint. Comparing centres would pin a wide tab that cannot travel far enough past a narrow one.
    public static int SwapTarget(ReadOnlySpan<float> widths, int dragged, float draggedLeft, float gap)
    {
        var slot = 0f;
        for (var i = 0; i < dragged; i++)
        {
            slot += widths[i] + gap;
        }

        if (dragged > 0)
        {
            var leftWidth = widths[dragged - 1];
            var leftCentre = slot - gap - (leftWidth / 2);
            if (draggedLeft < leftCentre) return dragged - 1;
        }

        if (dragged < widths.Length - 1)
        {
            var rightCentre = slot + widths[dragged] + gap + (widths[dragged + 1] / 2);
            if (draggedLeft + widths[dragged] > rightCentre) return dragged + 1;
        }

        return NoSwap;
    }
}
