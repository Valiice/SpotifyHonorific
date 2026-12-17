using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using SpotifyHonorific.Authentication;
using SpotifyHonorific.Configuration;
using SpotifyHonorific.Core;
using SpotifyHonorific.Updaters;
using SpotifyHonorific.Utils;
using Dalamud.Bindings.ImGui;
using System;
using System.Collections.Generic;

namespace SpotifyHonorific.Windows;

public class ConfigWindow : Window
{
    private const double ValidationRefreshSeconds = 0.5;
    private const double NerdStatsRefreshSeconds = 1;
    private const string CloseHint = "Hide. /spotifyhonorific brings it back.";
    private const string OfflineModeHint = "No Spotify login needed. Queueing songs from Nearby still needs one.";

    private static readonly string Title = "Spotify Honorific".ToUpperInvariant();

    private Config Config { get; init; }
    private Updater Updater { get; init; }
    private SpotifyPollingService SpotifyPollingService { get; init; }
    private NearbyListeningView NearbyListeningView { get; init; }

    private readonly PendingSave _pendingSave;
    private readonly SongSourceView _songSource;
    private readonly SpotifyLoginView _spotifyLogin;
    private readonly ActivityConfigEditor _activityConfigEditor;

    private bool _showAccountOnce;
    private List<string> _validationErrors = [];
    private int _validatedRevision = -1;
    private double _validatedAt;
    private int _issueCount;
    private string _issueLabel = string.Empty;
    private string _nerdStatsCache = string.Empty;
    private string? _rateLimitLabel;
    private DateTime _nerdStatsBuiltAt = DateTime.MinValue;

    public ConfigWindow(Config config, Updater updater, SpotifyAuthenticator spotifyAuthenticator, SpotifyPollingService spotifyPollingService, PlaybackState playbackState, NearbyListeningView nearbyListeningView, IChatGui chatGui) : base("Spotify Activity Honorific Config##configWindow", Theme.PanelFlags)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new(760, 420),
            MaximumSize = new(float.MaxValue, float.MaxValue)
        };

        Config = config;
        Updater = updater;
        SpotifyPollingService = spotifyPollingService;
        NearbyListeningView = nearbyListeningView;

        _pendingSave = new PendingSave(config);
        _songSource = new SongSourceView(config, updater);
        _spotifyLogin = new SpotifyLoginView(config, spotifyAuthenticator, spotifyPollingService, _pendingSave);
        _activityConfigEditor = new ActivityConfigEditor(config, playbackState, chatGui, _pendingSave);
    }

    internal bool PreviewLinuxBeta
    {
        get => _songSource.PreviewLinuxBeta;
        set => _songSource.PreviewLinuxBeta = value;
    }

    internal void AskAnyPlayer()
    {
        _songSource.AskAnyPlayer();
        _showAccountOnce = true;
        IsOpen = true;
    }

    public override void PreDraw() => Theme.PushWindow();

    public override void PostDraw() => Theme.PopWindow();

    public override void Draw()
    {
        using var colors = Theme.PanelColors();
        using var style = Theme.PanelStyle();

        var open = IsOpen;
        var showAccount = Theme.Header(Title, ref open, CloseHint, Config.ShowHeaderLinks);
        IsOpen = open;

        if (!Config.DiscordNoticeDismissed)
        {
            DiscordNotice.Draw(
                Config,
                "We now have a Discord!",
                "Help, ideas and release news for all of Vali's plugins.",
                "Join",
                ImGui.GetContentRegionAvail().X,
                markNew: false);
        }

        DrawPersistentHeader();
        DrawValidationErrors();
        ImGui.Spacing();

        using (var tabBar = ImRaii.TabBar("mainTabBar"))
        {
            if (tabBar)
            {
                DrawMainTabs(showAccount || _showAccountOnce);
                _showAccountOnce = false;
            }
        }

        // Tab switches hide an edited input before its deactivation check
        // can run; flush any pending save once nothing is being edited.
        if (_pendingSave.IsPending && !ImGui.IsAnyItemActive())
        {
            _pendingSave.Flush();
        }
    }

    public override void OnClose()
    {
        base.OnClose();
        SavePendingEdits();
    }

    public void SavePendingEdits() => _pendingSave.Flush();

    private void DrawMainTabs(bool showAccount)
    {
        using (var tab = ImRaii.TabItem("Config"))
        {
            if (tab)
            {
                using var body = ImRaii.Child("configBody");
                ImGui.Spacing();
                _activityConfigEditor.Draw();
            }
        }

        using (var tab = ImRaii.TabItem("Account", showAccount ? ImGuiTabItemFlags.SetSelected : ImGuiTabItemFlags.None))
        {
            if (tab)
            {
                using var body = ImRaii.Child("accountBody");
                ImGui.Spacing();
                DrawAccountTab();
            }
        }

        using (var tab = ImRaii.TabItem("Nearby"))
        {
            if (tab)
            {
                using var body = ImRaii.Child("nearbyBody");
                ImGui.Spacing();
                NearbyListeningView.Draw();
            }
        }
    }

    private void DrawPersistentHeader()
    {
        var enabled = Config.Enabled;
        if (ImGuiHelper.Toggle("Enabled##enabled", ref enabled, "Toggles the plugin on or off. When off, no Spotify polling is performed\nand no title updates are sent to Honorific."))
        {
            Config.Enabled = enabled;
            Config.Save();
            Updater.RequestActivityRefresh();
        }

        DrawStatusPills();
    }

    private void DrawStatusPills()
    {
        if (Updater.HonorificMissing)
        {
            ImGui.SameLine();
            Theme.Pill("Honorific missing", Theme.Red, "Honorific is not installed or not enabled, so your title cannot be shown.\nInstall Honorific (by Caraxi) from the Dalamud plugin installer.");
        }

        if (Updater.IsPausedForDuty)
        {
            ImGui.SameLine();
            Theme.Pill("paused in duty", Theme.Muted, "Your title comes back when you leave the duty.");
        }

        var lastError = SpotifyPollingService.LastError;
        if (Config.Enabled && !Config.UsesLocalMedia && lastError != null)
        {
            ImGui.SameLine();
            Theme.Pill("Spotify problem", Theme.Amber, lastError);
        }
    }

    private void DrawAccountTab()
    {
        _songSource.Draw();
        ImGui.Spacing();

        if (Config.UsesLocalMedia)
        {
            ImGui.Spacing();
            ImGui.TextColored(Theme.Muted, OfflineModeHint);
        }
        if (!Config.UsesLocalMedia || _spotifyLogin.InProgress)
        {
            _spotifyLogin.Draw();
        }
        ImGui.Spacing();

        var pauseInDuties = Config.PauseInDuties;
        if (ImGuiHelper.Toggle("Hide title in duties##pauseInDuties", ref pauseInDuties, "Removes your song title while you are in a duty and stops checking for songs until you leave."))
        {
            Config.PauseInDuties = pauseInDuties;
            Config.Save();
            Updater.RequestActivityRefresh();
        }

        ImGui.Spacing();
        var enableNotifications = Config.EnableNotifications;
        if (ImGuiHelper.Toggle("Notifications##notifications", ref enableNotifications, "Shows a periodic warning notification when the plugin is enabled\nbut Spotify is not authenticated."))
        {
            Config.EnableNotifications = enableNotifications;
            Config.Save();
        }

        ImGui.Spacing();
        var enableDebugLogging = Config.EnableDebugLogging;
        if (ImGuiHelper.Toggle("Debug Logging##debugLogging", ref enableDebugLogging, "Prints detailed status information to the FFXIV plugin log (open with /xllog).\nThis is very spammy and should be kept off unless you are debugging."))
        {
            Config.EnableDebugLogging = enableDebugLogging;
            Config.Save();
        }

        ImGui.Spacing();
        var debugTrace = Config.DebugTrace;
        if (ImGuiHelper.Toggle("Debug trace##debugTrace", ref debugTrace, "Records what the plugin sees and decides, for troubleshooting.\nThe file stays on this computer and contains nearby players' names and titles."))
        {
            Config.DebugTrace = Diagnostics.Enabled = debugTrace;
            Config.Save();
            Diagnostics.Event("trace enabled");
        }

        ImGui.Spacing();
        var showHeaderLinks = Config.ShowHeaderLinks;
        if (ImGuiHelper.Toggle("Show Support and Discord buttons##showHeaderLinks", ref showHeaderLinks, "Shows the Ko-fi Support and Discord buttons in the window header."))
        {
            Config.ShowHeaderLinks = showHeaderLinks;
            Config.Save();
        }

        ImGui.Spacing();
        var isSupporter = Config.IsHonorificSupporter;
        if (ImGuiHelper.Toggle("Supporter##supporter", ref isSupporter, "Tick this if you support Honorific on Ko-fi.\nUnlocks gradient glow styles (supporter-only feature in Honorific)."))
        {
            Config.IsHonorificSupporter = isSupporter;
            Config.Save();
        }

        ImGui.Spacing();
        var rateLimitProtection = Config.RateLimitProtection;
        if (ImGuiHelper.Toggle("Rate limit protection##rateLimitProtection", ref rateLimitProtection, "Checks Spotify less often to avoid Spotify's rate limits.\nTitle updates may lag a few seconds behind track changes.\nTurns itself on automatically if Spotify rate limits you.\nRecommended if you listen to music all day."))
        {
            Config.RateLimitProtection = rateLimitProtection;
            Config.Save();
        }

        ImGui.Spacing();
        DrawNerdStats();
    }

    private void DrawNerdStats()
    {
        if (!ImGui.CollapsingHeader("Nerd Stats##nerdStats")) return;

        var now = DateTime.Now;
        if ((now - _nerdStatsBuiltAt).TotalSeconds >= NerdStatsRefreshSeconds)
        {
            _nerdStatsCache = Updater.GetPerformanceStats();
            var remaining = SpotifyPollingService.RateLimitGate.Remaining(DateTime.UtcNow);
            _rateLimitLabel = remaining > TimeSpan.Zero ? $"rate limited, polling resumes in {remaining.TotalSeconds:0}s" : null;
            _nerdStatsBuiltAt = now;
        }

        if (_rateLimitLabel != null)
        {
            Theme.Pill(_rateLimitLabel, Theme.Amber);
        }

        ImGui.TextUnformatted(_nerdStatsCache);

        if (ImGui.Button("Copy stats##copyNerdStats"))
        {
            ImGui.SetClipboardText(_nerdStatsCache);
        }

        ImGui.SameLine();
        if (ImGui.Button("Copy full report (JSON)##copyNerdReport"))
        {
            ImGui.SetClipboardText(Updater.GetDiagnosticReportJson());
        }
        ImGuiHelper.HelpMarker("Copies a detailed machine-readable report for bug reports.\nIncludes your config and templates but never your Client ID,\nlogin tokens, or other players' character names.");
    }

    private void DrawValidationErrors()
    {
        // Validating parses every template, so it only reruns after a save or, while an edit is unsaved, twice a second.
        var now = ImGui.GetTime();
        if (Config.Revision != _validatedRevision || (_pendingSave.IsPending && now - _validatedAt >= ValidationRefreshSeconds))
        {
            ConfigValidator.Validate(Config, out _validationErrors);
            _validatedRevision = Config.Revision;
            _validatedAt = now;
        }

        var errors = _validationErrors;
        if (errors.Count == 0) return;

        if (_issueCount != errors.Count)
        {
            _issueCount = errors.Count;
            _issueLabel = errors.Count == 1 ? "1 issue" : $"{errors.Count} issues";
        }

        ImGui.SameLine();
        Theme.Pill(_issueLabel, Theme.Red);
        if (!ImGui.IsItemHovered()) return;

        using var tooltip = ImRaii.Tooltip();
        foreach (var error in errors)
        {
            ImGui.TextColored(Theme.Amber, error);
        }
    }
}
