using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using SpotifyHonorific.Windows;
using Dalamud.Bindings.ImGui;
using System.Numerics;

namespace SpotifyHonorific.Utils;

public static class ImGuiHelper
{
    private const float StrikeThickness = 3f;
    private const uint InvertRgb = 0x00FFFFFF;

    public static void TextError(string text) => TextWrapped(text, Theme.Red);

    public static void TextWarning(string text) => TextWrapped(text, Theme.Amber);

    public static void TextMuted(string text) => TextWrapped(text, Theme.Muted);

    public static float ButtonWidth(string label) => ImGui.CalcTextSize(label).X + (ImGui.GetStyle().FramePadding.X * 2);

    public static void HelpMarker(string tooltip)
    {
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(tooltip);
        }
    }

    public static bool Toggle(string label, ref bool value, string tooltip)
    {
        var changed = ImGui.Checkbox(label, ref value);
        HelpMarker(tooltip);
        return changed;
    }

    private static void TextWrapped(string text, Vector4 color)
    {
        using var textColor = ImRaii.PushColor(ImGuiCol.Text, color);
        ImGui.TextWrapped(text);
    }

    // Source: https://github.com/Caraxi/Honorific/blob/1.4.1.0/ConfigWindow.cs#L826
    private static Vector3 _editingColour = Vector3.One;
    public static bool DrawColorPicker(string label, ref Vector3? color, Vector2 checkboxSize)
    {
        var modified = false;
        ImGui.SetNextItemWidth(checkboxSize.X * 2);
        var frame = color == null ? Vector4.One : new Vector4(color.Value, 1);
        var cursor = ImGui.GetCursorScreenPos();
        var parentDrawList = ImGui.GetWindowDrawList();

        // The frame colours must be popped before the popup draws, while the combo itself stays open.
        var frameColors = ImRaii.PushColor(ImGuiCol.FrameBg, frame)
            .Push(ImGuiCol.FrameBgActive, frame)
            .Push(ImGuiCol.FrameBgHovered, frame);
        using var combo = ImRaii.Combo(label, color == null ? " " : "  ", ImGuiComboFlags.HeightLargest);
        frameColors.Dispose();

        if (color == null)
        {
            parentDrawList.AddLine(cursor, cursor + new Vector2(checkboxSize.X), ImGui.GetColorU32(Theme.Red), StrikeThickness * ImGuiHelpers.GlobalScale);
        }

        if (combo)
        {
            if (ImGui.IsWindowAppearing())
            {
                _editingColour = color ?? Vector3.One;
            }
            if (ImGui.ColorButton($"##ColorPickClear", Vector4.One, ImGuiColorEditFlags.NoTooltip))
            {
                color = null;
                modified = true;
                ImGui.CloseCurrentPopup();
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("Clear selected colour");
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }
            var drawList = ImGui.GetWindowDrawList();
            drawList.AddLine(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.GetColorU32(Theme.Red), StrikeThickness * ImGuiHelpers.GlobalScale);

            if (color != null)
            {
                ImGui.SameLine();
                if (ImGui.ColorButton($"##ColorPick_old", new Vector4(color.Value, 1), ImGuiColorEditFlags.NoTooltip))
                {
                    ImGui.CloseCurrentPopup();
                }
                if (ImGui.IsItemHovered())
                {
                    ImGui.SetTooltip("Revert to previous selection");
                    ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                }
            }

            ImGui.SameLine();

            if (ImGui.ColorButton("Confirm", new Vector4(_editingColour, 1), ImGuiColorEditFlags.NoTooltip, new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetItemRectSize().Y)))
            {
                color = _editingColour;
                modified = true;
                ImGui.CloseCurrentPopup();
            }
            var size = ImGui.GetItemRectSize();

            if (ImGui.IsItemHovered())
            {
                drawList.AddRectFilled(ImGui.GetItemRectMin(), ImGui.GetItemRectMax(), ImGui.GetColorU32(Theme.Shade));
                ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
            }

            var textSize = ImGui.CalcTextSize("Confirm");
            drawList.AddText(ImGui.GetItemRectMin() + (size / 2) - (textSize / 2), ImGui.ColorConvertFloat4ToU32(new Vector4(_editingColour, 1)) ^ InvertRgb, "Confirm");
            ImGui.ColorPicker3($"##ColorPick", ref _editingColour, ImGuiColorEditFlags.NoSidePreview | ImGuiColorEditFlags.NoSmallPreview);
        }

        return modified;
    }
}
