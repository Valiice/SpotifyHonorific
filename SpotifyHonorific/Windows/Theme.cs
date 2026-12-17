using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Utility;

namespace SpotifyHonorific.Windows;

internal static class Theme
{
    public const ImGuiWindowFlags CardFlags =
        ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar;

    public static readonly Vector4 Background = new(0.08f, 0.09f, 0.12f, 0.95f);
    public static readonly Vector4 Track = new(1f, 1f, 1f, 0.08f);
    public static readonly Vector4 Hover = new(1f, 1f, 1f, 0.16f);
    public static readonly Vector4 Pressed = new(1f, 1f, 1f, 0.24f);
    public static readonly Vector4 Shade = new(0.2f, 0.2f, 0.2f, 0.2f);
    public static readonly Vector4 Bright = new(0.93f, 0.94f, 0.97f, 1f);
    public static readonly Vector4 Muted = new(0.56f, 0.59f, 0.66f, 1f);
    public static readonly Vector4 Amber = new(0.98f, 0.69f, 0.28f, 1f);
    public static readonly Vector4 Red = new(0.96f, 0.39f, 0.39f, 1f);
    public static readonly Vector4 Blue = new(0.48f, 0.68f, 0.98f, 1f);
    public static readonly Vector4 Green = new(0.42f, 0.83f, 0.56f, 1f);

    public const string DiscordLink = "https://discord.gg/wyyashUwBF";
    public static readonly Vector4 Discord = new(0.345f, 0.396f, 0.949f, 1f);

    private const string SupportLink = "https://ko-fi.com/valiice";
    private const string DiscordLogo = "discord.png";
    private static readonly Vector4 DiscordHovered = Discord with { W = 0.8f };
    private static readonly Vector4 DiscordActive = new(0.28f, 0.32f, 0.8f, 1f);
    private static readonly Vector4 Support = new(1.0f, 0.35f, 0.35f, 0.9f);
    private static readonly Vector4 SupportActive = new(1.0f, 0.25f, 0.25f, 1.0f);
    private static readonly Vector4 SupportHovered = new(1.0f, 0.35f, 0.35f, 0.75f);
    private static readonly string Cog = FontAwesomeIcon.Cog.ToIconString();
    private static readonly string Times = FontAwesomeIcon.Times.ToIconString();
    private static float supportWidth;
    private static float discordWidth;
    private static ISharedImmediateTexture? discordLogo;

    public static void PushWindow()
    {
        var scale = ImGuiHelpers.GlobalScale;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 10 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(14, 12) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, Background);
    }

    public static void PopWindow()
    {
        ImGui.PopStyleColor();
        ImGui.PopStyleVar(3);
    }

    public static ImRaii.ColorDisposable ControlColors() =>
        ImRaii.PushColor(ImGuiCol.Text, Bright)
            .Push(ImGuiCol.CheckMark, Amber)
            .Push(ImGuiCol.FrameBg, Track)
            .Push(ImGuiCol.FrameBgHovered, Hover)
            .Push(ImGuiCol.FrameBgActive, Pressed)
            .Push(ImGuiCol.Button, Track)
            .Push(ImGuiCol.ButtonHovered, Hover)
            .Push(ImGuiCol.ButtonActive, Pressed);

    public static ImRaii.StyleDisposable ControlStyle() =>
        ImRaii.PushStyle(ImGuiStyleVar.FrameRounding, 5 * ImGuiHelpers.GlobalScale);

    public const ImGuiWindowFlags PanelFlags =
        ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

    public static ImRaii.ColorDisposable PanelColors() =>
        ControlColors()
            .Push(ImGuiCol.TextDisabled, Muted)
            .Push(ImGuiCol.Header, Track)
            .Push(ImGuiCol.HeaderHovered, Hover)
            .Push(ImGuiCol.HeaderActive, Pressed)
            .Push(ImGuiCol.Tab, Vector4.Zero)
            .Push(ImGuiCol.TabHovered, Hover)
            .Push(ImGuiCol.TabActive, Pressed)
            .Push(ImGuiCol.Separator, Track)
            .Push(ImGuiCol.TableHeaderBg, Track)
            .Push(ImGuiCol.TableBorderLight, Track)
            .Push(ImGuiCol.PopupBg, Background);

    public static ImRaii.StyleDisposable PanelStyle() =>
        ControlStyle()
            .Push(ImGuiStyleVar.TabRounding, 5 * ImGuiHelpers.GlobalScale)
            .Push(ImGuiStyleVar.PopupRounding, 6 * ImGuiHelpers.GlobalScale);

    public static bool Header(string title, ref bool open, string closeHint, bool showLinks)
    {
        ImGui.TextColored(Muted, title);

        var style = ImGui.GetStyle();
        float width;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            width = ImGui.CalcTextSize(Cog).X + ImGui.CalcTextSize(Times).X + (style.FramePadding.X * 4) + style.ItemSpacing.X;
        if (showLinks)
            width += supportWidth + discordWidth + (style.ItemSpacing.X * 2);

        ImGui.SameLine();
        // Right-aligning before the Support width is known would widen the auto-sized window for good.
        if (!showLinks || supportWidth > 0)
            ImGui.SetCursorPosX(Math.Max(ImGui.GetCursorPosX(), ImGui.GetWindowWidth() - style.WindowPadding.X - width));
        if (showLinks)
            DrawLinks();
        var settings = HeaderButton(Cog, "Settings");
        ImGui.SameLine();
        if (HeaderButton(Times, closeHint))
            open = false;
        return settings;
    }

    private static void DrawLinks()
    {
        if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Coffee, "Support", Support, SupportActive, SupportHovered))
            Util.OpenLink(SupportLink);
        supportWidth = ImGui.GetItemRectSize().X;
        ImGui.SameLine();
        if (DiscordButton("Discord"))
            Util.OpenLink(DiscordLink);
        discordWidth = ImGui.GetItemRectSize().X;
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Join Vali's Plugins on Discord: help, ideas and release news.");
        ImGui.SameLine();
    }

    public static bool DiscordButton(string label)
    {
        var style = ImGui.GetStyle();
        var icon = ImGui.GetTextLineHeight();
        var size = new Vector2((style.FramePadding.X * 2) + icon + style.ItemInnerSpacing.X + ImGui.CalcTextSize(label).X, ImGui.GetFrameHeight());
        var min = ImGui.GetCursorScreenPos();
        bool clicked;
        using (ImRaii.PushId(label))
        using (ImRaii.PushColor(ImGuiCol.Button, Discord).Push(ImGuiCol.ButtonHovered, DiscordHovered).Push(ImGuiCol.ButtonActive, DiscordActive))
            clicked = ImGui.Button("##discord", size);

        discordLogo ??= Plugin.TextureProvider.GetFromManifestResource(typeof(Theme).Assembly, DiscordLogo);
        var draw = ImGui.GetWindowDrawList();
        var iconMin = min + style.FramePadding;
        draw.AddImage(discordLogo.GetWrapOrEmpty().Handle, iconMin, iconMin + new Vector2(icon));
        draw.AddText(iconMin + new Vector2(icon + style.ItemInnerSpacing.X, 0), ImGui.GetColorU32(Bright), label);
        return clicked;
    }

    public static bool HeaderButton(string icon, string hint)
    {
        bool clicked;
        using (ImRaii.PushFont(UiBuilder.IconFont))
        using (ImRaii.PushColor(ImGuiCol.Button, Vector4.Zero).Push(ImGuiCol.Text, Muted))
            clicked = ImGui.SmallButton(icon);
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(hint);
        return clicked;
    }

    public static void Pill(string text, Vector4 color, string? hint = null)
    {
        var padding = new Vector2(8, 2) * ImGuiHelpers.GlobalScale;
        var size = ImGui.CalcTextSize(text) + (padding * 2);
        var min = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, min + size, ImGui.GetColorU32(color with { W = 0.18f }), size.Y / 2);
        draw.AddText(min + padding, ImGui.GetColorU32(color), text);
        ImGui.Dummy(size);
        if (hint is not null && ImGui.IsItemHovered())
            ImGui.SetTooltip(hint);
    }

    public static void Bar(float fraction, Vector4 color)
    {
        var size = new Vector2(ImGui.GetContentRegionAvail().X, 4 * ImGuiHelpers.GlobalScale);
        var min = ImGui.GetCursorScreenPos();
        var draw = ImGui.GetWindowDrawList();
        draw.AddRectFilled(min, min + size, ImGui.GetColorU32(Track), size.Y / 2);
        draw.AddRectFilled(min, min + new Vector2(size.X * Math.Clamp(fraction, 0, 1), size.Y), ImGui.GetColorU32(color), size.Y / 2);
        ImGui.Dummy(size);
    }

    // The panel size is only known after its content, so the content goes on the top draw channel first.
    public readonly struct Panel : IDisposable
    {
        private const float Spacing = 6;
        private static readonly Vector2 Padding = new(12, 8);

        private readonly Vector2 min;
        private readonly float width;
        private readonly Vector4 accent;
        private readonly Vector4 fill;

        public Panel(Vector4 accent, Vector4 fill, float width)
        {
            this.min = ImGui.GetCursorScreenPos();
            this.width = width;
            this.accent = accent;
            this.fill = fill;
            var padding = Padding * ImGuiHelpers.GlobalScale;
            var draw = ImGui.GetWindowDrawList();
            draw.ChannelsSplit(2);
            draw.ChannelsSetCurrent(1);
            ImGui.SetCursorScreenPos(this.min + padding);
            ImGui.BeginGroup();
            ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + width - (padding.X * 2));
        }

        public void Dispose()
        {
            ImGui.PopTextWrapPos();
            ImGui.EndGroup();
            var scale = ImGuiHelpers.GlobalScale;
            var rounding = 8 * scale;
            var max = new Vector2(this.min.X + this.width, ImGui.GetItemRectMax().Y + (Padding.Y * scale));
            var draw = ImGui.GetWindowDrawList();
            draw.ChannelsSetCurrent(0);
            draw.AddRectFilled(this.min, max, ImGui.GetColorU32(this.fill), rounding);
            draw.AddRectFilled(this.min, new Vector2(this.min.X + (3 * scale), max.Y), ImGui.GetColorU32(this.accent), rounding, ImDrawFlags.RoundCornersLeft);
            draw.ChannelsMerge();
            ImGui.SetCursorScreenPos(new Vector2(this.min.X, max.Y));
            // Reserve the full width so an auto-sized window grows to fit the panel.
            ImGui.Dummy(new Vector2(this.width, Spacing * scale));
        }
    }
}
