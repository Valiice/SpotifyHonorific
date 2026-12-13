using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Utils;
using System;
using System.Collections.Generic;
using System.Numerics;

namespace SpotifyHonorific.Windows;

// ImGui's reorderable tabs snap, so this strip is hand-drawn: the held tab follows the mouse and the others slide aside.
internal sealed class ConfigTabStrip
{
    private const float TabSlideSpeed = 18;
    private const string BlankTabName = "(Blank)";

    private readonly Dictionary<ActivityConfig, float> _tabX = [];
    private ActivityConfig? _dragged;
    private float _dragGrabOffset;

    public ActivityConfig? Selected { get; set; }

    public void Forget(ActivityConfig config) => _tabX.Remove(config);

    public bool Draw(List<ActivityConfig> configs)
    {
        if (Selected == null || !configs.Contains(Selected)) Selected = configs[^1];
        if (_tabX.Count > configs.Count) _tabX.Clear();
        if (_dragged != null && (!ImGui.IsMouseDown(ImGuiMouseButton.Left) || !configs.Contains(_dragged))) _dragged = null;

        var origin = ImGui.GetCursorScreenPos();
        var stripWidth = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetFrameHeight();
        var gap = ImGui.GetStyle().ItemInnerSpacing.X;
        var ease = 1f - MathF.Exp(-TabSlideSpeed * ImGui.GetIO().DeltaTime);
        var reordered = false;

        Span<float> widths = stackalloc float[configs.Count];
        for (var slot = 0; slot < widths.Length; slot++)
        {
            widths[slot] = TabWidth(configs[ListIndex(configs, slot)]);
        }
        var shrunk = TabStripLayout.ShrinkToFit(widths, stripWidth, gap);

        // A drag that starts while the tabs below are drawn takes effect next frame, so this frame keeps one consistent answer.
        var dragged = _dragged;
        var draggedSlot = dragged == null ? TabStripLayout.NoSwap : ListIndex(configs, configs.IndexOf(dragged));
        var draggedX = 0f;
        if (dragged != null)
        {
            draggedX = Math.Clamp(ImGui.GetMousePos().X - _dragGrabOffset, origin.X, Math.Max(origin.X, origin.X + stripWidth - widths[draggedSlot]));
            var targetSlot = TabStripLayout.SwapTarget(widths, draggedSlot, draggedX - origin.X, gap);
            if (targetSlot != TabStripLayout.NoSwap)
            {
                Swap(configs, draggedSlot, targetSlot, widths);
                draggedSlot = targetSlot;
                reordered = true;
            }
        }

        var slotX = origin.X;
        for (var slot = 0; slot < widths.Length; slot++)
        {
            var config = configs[ListIndex(configs, slot)];
            if (config != dragged)
            {
                var x = _tabX.TryGetValue(config, out var current) ? current + ((slotX - current) * ease) : slotX;
                _tabX[config] = x;
                DrawTab(config, new Vector2(x, origin.Y), new Vector2(widths[slot], height), shrunk);
            }
            slotX += widths[slot] + gap;
        }

        if (dragged != null)
        {
            _tabX[dragged] = draggedX;
            DrawTab(dragged, new Vector2(draggedX, origin.Y), new Vector2(widths[draggedSlot], height), shrunk);
        }

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(stripWidth, height));
        return reordered;
    }

    private static int ListIndex(List<ActivityConfig> configs, int slot) => configs.Count - 1 - slot;

    private static void Swap(List<ActivityConfig> configs, int slotA, int slotB, Span<float> widths)
    {
        var a = ListIndex(configs, slotA);
        var b = ListIndex(configs, slotB);
        (configs[a], configs[b]) = (configs[b], configs[a]);
        (widths[slotA], widths[slotB]) = (widths[slotB], widths[slotA]);
    }

    private void DrawTab(ActivityConfig config, Vector2 position, Vector2 size, bool shrunk)
    {
        using var id = ImRaii.PushId(config.GetHashCode());
        ImGui.SetCursorScreenPos(position);
        ImGui.InvisibleButton("configTab", size);

        if (ImGui.IsItemActivated())
        {
            Selected = config;
            _dragGrabOffset = ImGui.GetMousePos().X - position.X;
        }
        if (_dragged == null && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            _dragged = config;
        }

        var fill = config == Selected ? Theme.Pressed : ImGui.IsItemHovered() ? Theme.Hover : Vector4.Zero;
        var draw = ImGui.GetWindowDrawList();
        var style = ImGui.GetStyle();
        if (config == _dragged)
        {
            draw.AddRectFilled(position, position + size, ImGui.GetColorU32(Theme.Background with { W = 1f }), style.FrameRounding);
        }
        draw.AddRectFilled(position, position + size, ImGui.GetColorU32(fill), style.FrameRounding);
        draw.PushClipRect(position, position + size - new Vector2(style.FramePadding.X, 0), true);
        draw.AddText(position + style.FramePadding, ImGui.GetColorU32(ImGuiCol.Text), TabLabel(config));
        draw.PopClipRect();

        if (shrunk && _dragged == null && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(TabLabel(config));
        }
    }

    private static string TabLabel(ActivityConfig config) => string.IsNullOrWhiteSpace(config.Name) ? BlankTabName : config.Name;

    private static float TabWidth(ActivityConfig config) => ImGuiHelper.ButtonWidth(TabLabel(config));
}
