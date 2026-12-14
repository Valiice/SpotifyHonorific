using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using SpotifyHonorific.Core;

namespace SpotifyHonorific.Windows;

public sealed class ChangelogWindow : Window
{
    private const float Width = 430;
    private const float Height = 500;
    private static readonly string Title = "What's new in Spotify Honorific".ToUpperInvariant();

    private static readonly string Times = FontAwesomeIcon.Times.ToIconString();
    private static readonly ChangeKind[] GroupOrder = [ChangeKind.New, ChangeKind.Improved, ChangeKind.Fixed, ChangeKind.Note];

    private readonly Card[] cards;
    private readonly Config config;
    private readonly Action onClose;
    private bool scrollToTop;
    private bool showedDiscord;

    public ChangelogWindow(IReadOnlyList<Release> releases, Config config, Action onClose)
        : base("Changelog###SpotifyHonorificChangelog", ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoResize)
    {
        this.cards = releases.Select(ToCard).ToArray();
        this.config = config;
        this.onClose = onClose;
        this.SizeCondition = ImGuiCond.Always;
        this.Size = new Vector2(Width, Height);
    }

    public void Show(IReadOnlyList<Release> newReleases)
    {
        foreach (var card in this.cards)
            card.IsNew = newReleases.Any(r => r.Version == card.Version);
        this.scrollToTop = true;
        this.IsOpen = true;
    }

    public override void OnClose()
    {
        // Seen once is enough: later update popups should only carry release notes.
        if (this.showedDiscord && !this.config.DiscordNoticeDismissed)
        {
            this.config.DiscordNoticeDismissed = true;
            this.config.Save();
        }

        this.onClose();
    }

    public override void PreDraw()
    {
        var viewport = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(viewport.Pos + (viewport.Size / 2), ImGuiCond.FirstUseEver, new Vector2(0.5f));
        Theme.PushWindow();
    }

    public override void PostDraw() => Theme.PopWindow();

    public override void Draw()
    {
        this.DrawHeader();
        ImGuiHelpers.ScaledDummy(2);

        var footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        using (ImRaii.PushColor(ImGuiCol.ScrollbarBg, Vector4.Zero).Push(ImGuiCol.ScrollbarGrab, Theme.Track).Push(ImGuiCol.ScrollbarGrabHovered, Theme.Hover))
        using (var body = ImRaii.Child("##releases", new Vector2(0, -footer)))
        {
            if (body)
            {
                if (this.scrollToTop)
                {
                    ImGui.SetScrollY(0);
                    this.scrollToTop = false;
                }

                if (!this.config.DiscordNoticeDismissed)
                {
                    this.showedDiscord = true;
                    DiscordNotice.Draw(
                        this.config,
                        "Vali's Plugins is on Discord",
                        "Get help, share ideas and hear about updates for all of Vali's plugins in one place.",
                        "Join the Discord",
                        ImGui.GetContentRegionAvail().X,
                        markNew: true);
                }

                for (var i = 0; i < this.cards.Length; i++)
                {
                    using var id = ImRaii.PushId(i);
                    DrawCard(this.cards[i]);
                }
            }
        }

        using var colors = Theme.ControlColors();
        using var style = Theme.ControlStyle();
        if (ImGui.Button("Got it", new Vector2(-1, 0)))
            this.IsOpen = false;
    }

    private void DrawHeader()
    {
        ImGui.TextColored(Theme.Muted, Title);
        ImGui.SameLine();
        float closeWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            closeWidth = ImGui.CalcTextSize(Times).X + (ImGui.GetStyle().FramePadding.X * 2);
        ImGui.SetCursorPosX(ImGui.GetWindowContentRegionMax().X - closeWidth);
        if (Theme.HeaderButton(Times, "Close"))
            this.IsOpen = false;
    }

    private static void DrawCard(Card card)
    {
        var accent = card.IsNew ? Theme.Green : Theme.Muted with { W = 0.4f };
        using var panel = new Theme.Panel(accent, Theme.Track with { W = 0.05f }, ImGui.GetContentRegionAvail().X);
        using var spacing = ImRaii.PushStyle(ImGuiStyleVar.ItemSpacing, ImGui.GetStyle().ItemSpacing with { Y = 3 * ImGuiHelpers.GlobalScale });
        DrawVersionLine(card);
        if (card.Summary.Length > 0)
            ImGui.TextColored(Theme.Muted, card.Summary);
        foreach (var group in card.Groups)
            DrawGroup(group);
    }

    private static void DrawVersionLine(Card card)
    {
        ImGui.TextColored(Theme.Bright, card.Label);
        if (card.Date.Length > 0)
        {
            ImGui.SameLine();
            ImGui.TextColored(Theme.Muted, card.Date);
        }

        if (card.IsNew)
        {
            ImGui.SameLine();
            Theme.Pill("NEW", Theme.Green);
        }
    }

    private static void DrawGroup(Group group)
    {
        var scale = ImGuiHelpers.GlobalScale;
        var color = KindColor(group.Kind);
        if (group.Kind != ChangeKind.Note)
        {
            ImGuiHelpers.ScaledDummy(2);
            ImGui.TextColored(color, KindLabel(group.Kind));
        }

        var radius = 2.5f * scale;
        foreach (var text in group.Texts)
        {
            var pos = ImGui.GetCursorScreenPos();
            ImGui.GetWindowDrawList().AddCircleFilled(pos + new Vector2(radius + (2 * scale), ImGui.GetTextLineHeight() / 2), radius, ImGui.GetColorU32(color with { W = 0.8f }));
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (12 * scale));
            using (ImRaii.Group())
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Bright))
                ImGui.TextWrapped(text);
        }
    }

    private static Card ToCard(Release release) => new(
        release.Version,
        $"v{release.Label}",
        release.Date,
        release.Summary,
        GroupOrder
            .Select(kind => new Group(kind, release.Changes.Where(c => c.Kind == kind).Select(c => c.Text).ToArray()))
            .Where(g => g.Texts.Length > 0)
            .ToArray());

    private static string KindLabel(ChangeKind kind) => kind switch
    {
        ChangeKind.New => "NEW",
        ChangeKind.Improved => "IMPROVED",
        ChangeKind.Fixed => "FIXED",
        _ => string.Empty,
    };

    private static Vector4 KindColor(ChangeKind kind) => kind switch
    {
        ChangeKind.New => Theme.Green,
        ChangeKind.Improved => Theme.Blue,
        ChangeKind.Fixed => Theme.Amber,
        _ => Theme.Muted,
    };

    private sealed record Group(ChangeKind Kind, string[] Texts);

    private sealed record Card(Version Version, string Label, string Date, string Summary, Group[] Groups)
    {
        public bool IsNew { get; set; }
    }
}
