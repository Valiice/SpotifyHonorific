using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Gradient;
using SpotifyHonorific.Utils;
using System;
using System.Numerics;

namespace SpotifyHonorific.Windows;

internal sealed class TitleStyleEditor
{
    private const float GradientComboWidth = 160;
    private const float AnimationComboWidth = 100;
    private static readonly Vector3 DefaultGradientStart = new(0.81f, 0.35f, 0.82f);
    private static readonly Vector3 DefaultGradientEnd = new(1f, 0.84f, 0f);

    private static readonly GradientAnimationStyle[] AnimationStyles = [GradientAnimationStyle.Wave, GradientAnimationStyle.Pulse, GradientAnimationStyle.Static];
    private static readonly string[] AnimationStyleNames = ["Wave", "Pulse", "Static"];

    private readonly Config _config;
    private readonly ImGuiHelper _imGuiHelper;

    public TitleStyleEditor(Config config, ImGuiHelper imGuiHelper)
    {
        _config = config;
        _imGuiHelper = imGuiHelper;
    }

    public void Draw(ActivityConfig activityConfig)
    {
        var isPrefix = activityConfig.IsPrefix;
        if (ImGui.Checkbox("Prefix###Prefix", ref isPrefix))
        {
            activityConfig.IsPrefix = isPrefix;
            _config.Save();
        }

        ImGui.SameLine();

        var checkboxSize = new Vector2(ImGui.GetTextLineHeightWithSpacing(), ImGui.GetTextLineHeightWithSpacing());

        var color = activityConfig.Color;
        if (_imGuiHelper.DrawColorPicker("Color###Color", ref color, checkboxSize))
        {
            activityConfig.Color = color;
            _config.Save();
        }

        DrawGlowPicker(activityConfig, checkboxSize);

        if (!_config.IsHonorificSupporter)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("Gradient Glow");
            ImGuiHelper.HelpMarker("Gradient glow styles are available for Ko-fi supporters.\nEnable the Supporter option in the Account tab to unlock.");
        }
        else
        {
            ImGui.Spacing();
            if (ImGui.CollapsingHeader("Gradient Glow###CollapsingGradient"))
            {
                using var indent = ImRaii.PushIndent(ActivityConfigEditor.SectionIndent);
                DrawGradientSettings(activityConfig, checkboxSize);
            }
        }
    }

    // Gradients are only sent for supporters, and presets are sent without the glow colour.
    private void DrawGlowPicker(ActivityConfig activityConfig, Vector2 checkboxSize)
    {
        var twoColour = _config.IsHonorificSupporter && activityConfig.GradientColourSet == ActivityConfig.TwoColourSet;
        var plainGlow = !_config.IsHonorificSupporter || activityConfig.GradientColourSet == null;
        if (!plainGlow && !twoColour) return;

        ImGui.SameLine();
        var glow = activityConfig.Glow;
        if (_imGuiHelper.DrawColorPicker(twoColour ? "Color 1###GradColor1" : "Glow###Glow", ref glow, checkboxSize))
        {
            activityConfig.Glow = glow;
            _config.Save();
        }
    }

    private void DrawGradientSettings(ActivityConfig activityConfig, Vector2 checkboxSize)
    {
        DrawGradientCombo(activityConfig);

        if (activityConfig.GradientColourSet == null) return;

        ImGui.SameLine();
        var animStyle = activityConfig.GradientAnimationStyle ?? GradientAnimationStyle.Wave;
        var animIndex = Array.IndexOf(AnimationStyles, animStyle);
        if (animIndex < 0) animIndex = 0;
        ImGui.SetNextItemWidth(AnimationComboWidth * ImGuiHelpers.GlobalScale);
        if (ImGui.Combo("###AnimStyle", ref animIndex, AnimationStyleNames, AnimationStyleNames.Length))
        {
            activityConfig.GradientAnimationStyle = AnimationStyles[animIndex];
            _config.Save();
        }

        if (activityConfig.GradientColourSet == ActivityConfig.TwoColourSet)
        {
            var color3 = activityConfig.Color3;
            if (_imGuiHelper.DrawColorPicker("Color 2###GradColor2", ref color3, checkboxSize))
            {
                activityConfig.Color3 = color3;
                _config.Save();
            }
        }
        else
        {
            ImGui.NewLine();
        }
    }

    private void DrawGradientCombo(ActivityConfig activityConfig)
    {
        var currentLabel = activityConfig.GradientColourSet switch
        {
            null => "None",
            ActivityConfig.TwoColourSet => "Two Color",
            var i => GradientPresets.GetName(i!.Value)
        };

        ImGui.SetNextItemWidth(GradientComboWidth * ImGuiHelpers.GlobalScale);
        using var combo = ImRaii.Combo("###Gradient", currentLabel);
        if (!combo) return;

        if (ImGui.Selectable("None", activityConfig.GradientColourSet == null))
        {
            activityConfig.GradientColourSet = null;
            activityConfig.GradientAnimationStyle = null;
            _config.Save();
        }

        if (ImGui.Selectable("Two Color", activityConfig.GradientColourSet == ActivityConfig.TwoColourSet))
        {
            activityConfig.GradientColourSet = ActivityConfig.TwoColourSet;
            activityConfig.GradientAnimationStyle ??= GradientAnimationStyle.Wave;
            activityConfig.Glow ??= DefaultGradientStart;
            activityConfig.Color3 ??= DefaultGradientEnd;
            _config.Save();
        }

        ImGui.Separator();

        for (var i = 0; i < GradientPresets.NumPresets; i++)
        {
            if (ImGui.Selectable(GradientPresets.GetName(i), activityConfig.GradientColourSet == i))
            {
                activityConfig.GradientColourSet = i;
                activityConfig.GradientAnimationStyle ??= GradientAnimationStyle.Wave;
                _config.Save();
            }
        }
    }
}
