using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using SpotifyHonorific.Core;
using SpotifyHonorific.Updaters;
using SpotifyHonorific.Utils;
using System.Numerics;

namespace SpotifyHonorific.Windows;

internal sealed class SongSourceView
{
    private const string AnyPlayerWarning = "Anything playing on this PC can become your title, including videos and streams.";
    private const string AnyPlayerConfirmHeading = "ARE YOU SURE?";
    private const string AnyPlayerConfirmText =
        "Whatever plays on this PC becomes your title for everyone nearby to read:\n" +
        "YouTube videos, Twitch streams, Twitter clips and anything else with sound.\n" +
        "Browsers share only one tab, which is not always the one you hear.";
    private const float ConfirmHeadingScale = 1.3f;
    private const string LinuxBetaLabel = "Linux beta";
    private const string LinuxBetaHint =
        "Offline mode and Any player are in beta on Linux.\n" +
        "They work in testing, but players have not confirmed them yet.\n" +
        "If your title stays empty, turn on Debug trace in settings and send us trace.log.";

    private const string FlatpakIntro = "The Flatpak keeps XIVLauncher separate from your other apps, so you need to allow it once:";
    private const string FlatpakCopyStep = "1. Copy the command below, paste it into a terminal and press Enter. (Steam Deck: in Desktop Mode, open Konsole.)";
    // Flatpak reads permissions when the app starts, so restarting only the game from an open launcher is not enough.
    private const string FlatpakRestartStep = "2. Close XIVLauncher completely and open it again.";
    private const string FlatsealHint = "No terminal? In Flatseal, pick XIVLauncher, go to Session Bus and add org.mpris.MediaPlayer2.* under Talks.";
    private const float CommandBoxRounding = 6f;
    private static readonly Vector2 CommandBoxPadding = new(10, 8);
    private static readonly string CopyIcon = FontAwesomeIcon.Copy.ToIconString();

    private readonly Config _config;
    private readonly Updater _updater;
    private bool _confirmAnyPlayer;
    private bool _commandCopied;

    public bool PreviewLinuxBeta { get; set; }

    public SongSourceView(Config config, Updater updater)
    {
        _config = config;
        _updater = updater;
    }

    public void AskAnyPlayer() => _confirmAnyPlayer = true;

    public void Draw()
    {
        ImGui.TextColored(Theme.Muted, "SONG SOURCE");
        DrawLinuxPreviewToggle();
        DrawOption("Spotify account##songSourceAccount", SongSource.SpotifyAccount, "Asks Spotify's servers, so it needs a Spotify login.\nAlso sees music playing on your phone or other devices.");
        DrawOption("Offline mode##songSourceOffline", SongSource.LocalSpotify, "Reads the Spotify app on this PC. No login needed.\nOnly sees music playing on this PC. Works on Windows and Linux, not on Mac.");
        DrawOption("Any player on this PC##songSourceAny", SongSource.LocalAnyPlayer, "Like offline mode, but for any player: browsers, foobar2000, MusicBee and more.\nSpotify wins when several are playing.");
        DrawAnyPlayerConfirm();

        if (_config.SongSource == SongSource.LocalAnyPlayer)
        {
            using (ImRaii.PushIndent())
            {
                var musicOnly = _config.AnyPlayerMusicOnly;
                if (ImGuiHelper.Toggle("Only music, skip videos##anyPlayerMusicOnly", ref musicOnly, "Only uses players that report an album, like Spotify, foobar2000 and MusicBee.\nSkips YouTube videos, Twitch and Twitter, but also YouTube Music songs that come without an album."))
                {
                    _config.AnyPlayerMusicOnly = musicOnly;
                    _config.Save();
                }

                if (!musicOnly) ImGuiHelper.TextWarning(AnyPlayerWarning);
            }
        }

        DrawLocalMediaUnavailable();
    }

    private void DrawLinuxPreviewToggle()
    {
        if (!Plugin.PluginInterface.IsDev) return;

        var preview = PreviewLinuxBeta;
        if (ImGuiHelper.Toggle("Preview Linux (dev build only)##previewLinux", ref preview, "Shows the Linux beta labels and the Flatpak guide as a Linux Flatpak player sees them."))
            PreviewLinuxBeta = preview;
    }

    private void DrawLocalMediaUnavailable()
    {
        if (!_config.UsesLocalMedia) return;
        var reason = PreviewLinuxBeta ? LinuxMediaReader.FlatpakBlockedText : _updater.LocalMediaUnavailableReason;
        if (reason == null) return;

        if (reason == LinuxMediaReader.FlatpakBlockedText) DrawFlatpakGuide();
        else ImGuiHelper.TextWarning(reason);
    }

    private void DrawFlatpakGuide()
    {
        ImGuiHelper.TextWarning(LinuxMediaReader.FlatpakBlockedText);
        ImGui.TextWrapped(FlatpakIntro);
        ImGui.TextWrapped(FlatpakCopyStep);
        ImGui.TextWrapped(FlatpakRestartStep);
        DrawFlatpakCommand();
        ImGuiHelper.TextMuted(FlatsealHint);
    }

    private void DrawFlatpakCommand()
    {
        var scale = ImGuiHelpers.GlobalScale;
        var padding = CommandBoxPadding * scale;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(ImGui.GetContentRegionAvail().X, ImGui.GetTextLineHeight() + (padding.Y * 2));
        ImGui.GetWindowDrawList().AddRectFilled(start, start + size, ImGui.GetColorU32(Theme.Track), CommandBoxRounding * scale);

        ImGui.SetCursorScreenPos(start + padding);
        ImGui.TextUnformatted(LinuxMediaReader.FlatpakOverride);

        float iconWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            iconWidth = ImGuiHelper.ButtonWidth(CopyIcon);
        ImGui.SetCursorScreenPos(new Vector2(start.X + size.X - padding.X - iconWidth, start.Y + padding.Y));
        if (Theme.HeaderButton(CopyIcon, _commandCopied ? "Copied" : "Copy command"))
        {
            ImGui.SetClipboardText(LinuxMediaReader.FlatpakOverride);
            _commandCopied = true;
        }
        if (!ImGui.IsItemHovered()) _commandCopied = false;

        ImGui.SetCursorScreenPos(start);
        ImGui.Dummy(size);
    }

    private void DrawAnyPlayerConfirm()
    {
        if (!_confirmAnyPlayer) return;

        using var indent = ImRaii.PushIndent();
        DrawBoldHeading(AnyPlayerConfirmHeading, Theme.Red);
        ImGui.TextUnformatted(AnyPlayerConfirmText);

        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Red))
        {
            if (ImGui.Button("Yes, use any player##anyPlayerConfirm"))
            {
                _confirmAnyPlayer = false;
                _config.SongSource = SongSource.LocalAnyPlayer;
                _config.Save();
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel##anyPlayerCancel"))
        {
            _confirmAnyPlayer = false;
        }
    }

    // No bold font is loaded, so the text is drawn twice one pixel apart.
    private static void DrawBoldHeading(string text, Vector4 color)
    {
        ImGui.SetWindowFontScale(ConfirmHeadingScale);
        var position = ImGui.GetCursorPos();
        ImGui.TextColored(color, text);
        var after = ImGui.GetCursorPos();
        ImGui.SetCursorPos(position + new Vector2(ImGuiHelpers.GlobalScale, 0));
        ImGui.TextColored(color, text);
        ImGui.SetCursorPos(after);
        ImGui.SetWindowFontScale(1f);
    }

    private void DrawOption(string label, SongSource source, string tooltip)
    {
        if (ImGui.RadioButton(label, _config.SongSource == source))
        {
            _confirmAnyPlayer = source == SongSource.LocalAnyPlayer && _config.SongSource != source;
            if (!_confirmAnyPlayer && _config.SongSource != source)
            {
                _config.SongSource = source;
                _config.Save();
            }
        }
        ImGuiHelper.HelpMarker(tooltip);

        if (source != SongSource.SpotifyAccount && (PreviewLinuxBeta || LocalMediaSource.IsLinuxHost))
        {
            ImGui.SameLine();
            Theme.Pill(LinuxBetaLabel, Theme.Amber, LinuxBetaHint);
        }
    }
}
