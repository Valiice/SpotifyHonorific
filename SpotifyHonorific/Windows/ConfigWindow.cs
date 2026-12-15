using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Authentication;
using SpotifyHonorific.Configuration;
using SpotifyHonorific.Core;
using SpotifyHonorific.Gradient;
using SpotifyHonorific.Updaters;
using SpotifyHonorific.Utils;
using Dalamud.Bindings.ImGui;
using System.Numerics;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SpotifyHonorific.Windows;

public class ConfigWindow : Window
{
    private const int SPOTIFY_CLIENT_ID_MAX_LENGTH = 100;
    private const ushort MAX_INPUT_LENGTH = ushort.MaxValue;
    private const float SectionIndent = 10;
    private const float MinTitleInputHeight = 120;
    private const float VariablesTableHeight = 200;
    private const float GradientComboWidth = 160;
    private const float AnimationComboWidth = 100;
    private const double ValidationRefreshSeconds = 0.5;
    private const string SpotifyDashboardUrl = "https://developer.spotify.com/dashboard";

    private const string CloseHint = "Hide. /spotifyhonorific brings it back.";
    private const string SetupInstructions =
        "Instructions:\n" +
        "1. Open the Spotify Developer Dashboard (button above).\n" +
        "2. Create a new App and tick Web API.\n" +
        "3. Copy the redirect URI (button above) into the app's Redirect URIs, click Add, then Save.\n" +
        "4. Paste the app's Client ID here.\n" +
        "5. Click 'Authenticate with Spotify' to log in.";
    private const int PASTED_URL_MAX_LENGTH = 2048;
    private const string LoginFallbackHint =
        "Browser did not open? Copy the login link into your browser.\n" +
        "Page after login did not load? Paste its full address below.";
    private const string AuthFailedMessage =
        "Login did not finish. Check that the Client ID is right and that the redirect URI is saved in your Spotify app, then try again.";

    private static readonly string Title = "Spotify Honorific".ToUpperInvariant();

    private static readonly (string Name, string Kind)[] TemplateVariables =
    [
        ("Activity.Name", "text"),
        ("Activity.Artists", "list of artists"),
        ("Activity.Artists[0].Name", "text"),
        ("Activity.Album.Name", "text"),
        ("Activity.DurationMs", "number (milliseconds)"),
        ("Activity.ProgressMs", "number (milliseconds)"),
        ("Context.SecsElapsed", "number (seconds)"),
    ];

    private static readonly GradientAnimationStyle[] AnimationStyles = [GradientAnimationStyle.Wave, GradientAnimationStyle.Pulse, GradientAnimationStyle.Static];
    private static readonly string[] AnimationStyleNames = ["Wave", "Pulse", "Static"];

    private Config Config { get; init; }
    private ImGuiHelper ImGuiHelper { get; init; }
    private Updater Updater { get; init; }
    private SpotifyAuthenticator SpotifyAuthenticator { get; init; }
    private SpotifyPollingService SpotifyPollingService { get; init; }
    private PlaybackState PlaybackState { get; init; }
    private NearbyListeningView NearbyListeningView { get; init; }

    private string _spotifyClientIdBuffer = string.Empty;

    private string _lastAuthTimeString = string.Empty;
    private DateTime _cachedAuthTime;
    private string[] _cachedConfigNames = [];
    private int _cachedConfigCount;
    private bool _confirmDeleteAll;
    private readonly TemplatePreview _templatePreview = new();
    private readonly ConfigTabStrip _tabStrip = new();
    private List<string> _validationErrors = [];
    private int _validatedRevision = -1;
    private double _validatedAt;
    private int _issueCount;
    private string _issueLabel = string.Empty;
    private float _belowTitleInputHeight;
    private bool _pendingSave;
    private bool _authInProgress;
    private bool _authFailed;
    private string _pastedCallbackUrl = string.Empty;
    private bool _pasteRejected;
    private string _nerdStatsCache = string.Empty;
    private DateTime _nerdStatsBuiltAt = DateTime.MinValue;

    private const string RecreateText = "Recreate Defaults";

    public ConfigWindow(Config config, ImGuiHelper imGuiHelper, Updater updater, SpotifyAuthenticator spotifyAuthenticator, SpotifyPollingService spotifyPollingService, PlaybackState playbackState, NearbyListeningView nearbyListeningView) : base("Spotify Activity Honorific Config##configWindow", Theme.PanelFlags)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new(760, 420),
            MaximumSize = new(float.MaxValue, float.MaxValue)
        };

        Config = config;
        ImGuiHelper = imGuiHelper;
        Updater = updater;
        SpotifyAuthenticator = spotifyAuthenticator;
        SpotifyPollingService = spotifyPollingService;
        PlaybackState = playbackState;
        NearbyListeningView = nearbyListeningView;

        _spotifyClientIdBuffer = Config.SpotifyClientId;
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
                DrawMainTabs(showAccount);
            }
        }

        // Tab switches hide an edited input before its deactivation check
        // can run; flush any pending save once nothing is being edited.
        if (_pendingSave && !ImGui.IsAnyItemActive())
        {
            SaveIfPending();
        }    }

    private void DrawMainTabs(bool showAccount)
    {
        using (var tab = ImRaii.TabItem("Config"))
        {
            if (tab)
            {
                using var body = ImRaii.Child("configBody");
                ImGui.Spacing();
                DrawActiveConfigSelector();
                ImGui.Spacing();
                DrawActivityConfigTabs();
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

    private static bool DrawToggle(string label, ref bool value, string tooltip)
    {
        var changed = ImGui.Checkbox(label, ref value);
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(tooltip);
        }
        return changed;
    }

    private void DrawPersistentHeader()
    {
        var enabled = Config.Enabled;
        if (DrawToggle("Enabled##enabled", ref enabled, "Toggles the plugin on or off. When off, no Spotify polling is performed\nand no title updates are sent to Honorific."))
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
        if (Config.Enabled && lastError != null)
        {
            ImGui.SameLine();
            Theme.Pill("Spotify problem", Theme.Amber, lastError);
        }
    }

    private void DrawAccountTab()
    {
        DrawSpotifySetup();
        ImGui.Spacing();

        var pauseInDuties = Config.PauseInDuties;
        if (DrawToggle("Hide title in duties##pauseInDuties", ref pauseInDuties, "Removes your song title while you are in a duty and stops checking Spotify until you leave."))
        {
            Config.PauseInDuties = pauseInDuties;
            Config.Save();
            Updater.RequestActivityRefresh();
        }

        ImGui.Spacing();
        var enableNotifications = Config.EnableNotifications;
        if (DrawToggle("Notifications##notifications", ref enableNotifications, "Shows a periodic warning notification when the plugin is enabled\nbut Spotify is not authenticated."))
        {
            Config.EnableNotifications = enableNotifications;
            Config.Save();
        }

        ImGui.Spacing();
        var enableDebugLogging = Config.EnableDebugLogging;
        if (DrawToggle("Debug Logging##debugLogging", ref enableDebugLogging, "Prints detailed status information to the FFXIV plugin log (open with /xllog).\nThis is very spammy and should be kept off unless you are debugging."))
        {
            Config.EnableDebugLogging = enableDebugLogging;
            Config.Save();
        }

        ImGui.Spacing();
        var debugTrace = Config.DebugTrace;
        if (DrawToggle("Debug trace##debugTrace", ref debugTrace, "Records what the plugin sees and decides, for troubleshooting.\nThe file stays on this computer and contains nearby players' names and titles."))
        {
            Config.DebugTrace = Diagnostics.Enabled = debugTrace;
            Config.Save();
            Diagnostics.Event("trace enabled");
        }

        ImGui.Spacing();
        var showHeaderLinks = Config.ShowHeaderLinks;
        if (DrawToggle("Show Support and Discord buttons##showHeaderLinks", ref showHeaderLinks, "Shows the Ko-fi Support and Discord buttons in the window header."))
        {
            Config.ShowHeaderLinks = showHeaderLinks;
            Config.Save();
        }

        ImGui.Spacing();
        var isSupporter = Config.IsHonorificSupporter;
        if (DrawToggle("Supporter##supporter", ref isSupporter, "Tick this if you support Honorific on Ko-fi.\nUnlocks gradient glow styles (supporter-only feature in Honorific)."))
        {
            Config.IsHonorificSupporter = isSupporter;
            Config.Save();
        }

        ImGui.Spacing();
        var rateLimitProtection = Config.RateLimitProtection;
        if (DrawToggle("Rate limit protection##rateLimitProtection", ref rateLimitProtection, "Checks Spotify less often to avoid Spotify's rate limits.\nTitle updates may lag a few seconds behind track changes.\nTurns itself on automatically if Spotify rate limits you.\nRecommended if you listen to music all day."))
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
        if ((now - _nerdStatsBuiltAt).TotalSeconds >= 1)
        {
            _nerdStatsCache = Updater.GetPerformanceStats();
            _nerdStatsBuiltAt = now;
        }

        var remaining = SpotifyPollingService.RateLimitGate.Remaining(now);
        if (remaining > TimeSpan.Zero)
        {
            Theme.Pill($"rate limited, polling resumes in {remaining.TotalSeconds:0}s", Theme.Amber);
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
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Copies a detailed machine-readable report for bug reports.\nIncludes your config and templates but never your Client ID,\nlogin tokens, or other players' character names.");
        }
    }

    private void SaveIfPending()
    {
        if (!_pendingSave) return;
        _pendingSave = false;
        Config.Save();
    }

    public override void OnClose()
    {
        base.OnClose();
        SaveIfPending();
    }

    private void DrawValidationErrors()
    {
        // Validating parses every template, so it only reruns after a save or, while an edit is unsaved, twice a second.
        var now = ImGui.GetTime();
        if (Config.Revision != _validatedRevision || (_pendingSave && now - _validatedAt >= ValidationRefreshSeconds))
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

    private void DrawActiveConfigSelector()
    {
        if (Config.ActivityConfigs.Count == 0)
        {
            ImGui.TextColored(Theme.Red, "No configs available. Create one below.");
            return;
        }

        ImGui.Text("Active Config:");
        ImGui.SameLine();

        if (_cachedConfigCount != Config.ActivityConfigs.Count)
        {
            _cachedConfigNames = new string[Config.ActivityConfigs.Count];
            for (var i = 0; i < Config.ActivityConfigs.Count; i++)
            {
                var name = Config.ActivityConfigs[i].Name;
                _cachedConfigNames[i] = string.IsNullOrWhiteSpace(name) ? $"(Blank #{i + 1})" : name;
            }
            _cachedConfigCount = Config.ActivityConfigs.Count;
        }

        var currentIndex = ValidationHelper.FindActiveConfigIndex(Config.ActivityConfigs, Config.ActiveConfigId);

        if (ImGui.Combo("##activeConfig", ref currentIndex, _cachedConfigNames, _cachedConfigNames.Length))
        {
            Config.ActiveConfigId = Config.ActivityConfigs[currentIndex].Id;
            Config.Save();
        }

        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Select which config template to use when Spotify is playing.\nCreate additional configs in the tabs below for different styles.");
        }
    }

    private void DrawSpotifySetup()
    {
        ImGui.TextColored(Theme.Muted, "SPOTIFY SETUP");

        if (ImGui.Button("Open Spotify Dashboard"))
        {
            Util.OpenLink(SpotifyDashboardUrl);
        }
        ImGui.SameLine();
        if (ImGui.Button("Copy redirect URI"))
        {
            ImGui.SetClipboardText(SpotifyAuthenticator.RedirectUri);
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"{SpotifyAuthenticator.RedirectUri}\nAdd this exactly to your Spotify app's Redirect URIs.");
        }

        if (ImGui.InputText("Spotify Client ID", ref _spotifyClientIdBuffer, SPOTIFY_CLIENT_ID_MAX_LENGTH))
        {
            Config.SpotifyClientId = _spotifyClientIdBuffer.Trim();
            _pendingSave = true;
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            SaveIfPending();
        }

        DrawAuthenticateButton();

        ImGui.SameLine();
        DrawAuthenticationState();

        if (_authInProgress)
        {
            DrawLoginFallback();
        }

        if (_authFailed)
        {
            ImGuiHelper.TextWarning(AuthFailedMessage);
        }
    }

    private void DrawLoginFallback()
    {
        ImGui.TextColored(Theme.Muted, LoginFallbackHint);

        var loginUrl = SpotifyAuthenticator.LoginUrl;
        using (ImRaii.Disabled(loginUrl == null))
        {
            if (ImGui.Button("Copy login link") && loginUrl != null)
            {
                ImGui.SetClipboardText(loginUrl);
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel login"))
        {
            SpotifyAuthenticator.Cancel();
        }

        ImGui.InputTextWithHint("##pastedCallback", "http://127.0.0.1:5000/callback?code=...", ref _pastedCallbackUrl, PASTED_URL_MAX_LENGTH);
        ImGui.SameLine();
        if (ImGui.Button("Submit"))
        {
            _pasteRejected = !SpotifyAuthenticator.SubmitPastedUrl(_pastedCallbackUrl);
        }
        if (_pasteRejected)
        {
            ImGuiHelper.TextWarning("That address has no login code. Copy the full address from the browser's address bar.");
        }
    }

    private void DrawAuthenticateButton()
    {
        var hasClientId = !Config.SpotifyClientId.IsNullOrWhitespace();
        using (ImRaii.Disabled(_authInProgress || !hasClientId))
        {
            if (ImGui.Button(_authInProgress ? "Waiting for browser login...###authenticate" : "Authenticate with Spotify###authenticate"))
            {
                _ = StartSpotifyAuth();
            }
        }
        if (!hasClientId && ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip("Paste your Client ID first.");
        }
    }

    private void DrawAuthenticationState()
    {
        if (Config.SpotifyRefreshToken.IsNullOrWhitespace())
        {
            Theme.Pill("not authenticated", Theme.Red, SetupInstructions);
            return;
        }

        if (_cachedAuthTime != Config.LastSpotifyAuthTime)
        {
            _lastAuthTimeString = $"Last refresh: {Config.LastSpotifyAuthTime}";
            _cachedAuthTime = Config.LastSpotifyAuthTime;
        }
        Theme.Pill("authenticated", Theme.Green, SetupInstructions);
        ImGui.SameLine();
        ImGui.TextColored(Theme.Muted, _lastAuthTimeString);
    }

    private void DrawActivityConfigTabs()
    {
        var spacing = ImGui.GetStyle().ItemSpacing.X;
        var deleteWidth = _confirmDeleteAll
            ? ImGuiHelper.ButtonWidth("Confirm delete all?") + spacing + ImGuiHelper.ButtonWidth("Cancel")
            : ImGuiHelper.ButtonWidth("Delete All");
        var recreatePos = ImGui.GetContentRegionMax().X - ImGuiHelper.ButtonWidth(RecreateText) - spacing - deleteWidth;

        if (ImGui.Button("New##activityConfigsNew"))
        {
            var newConfig = new ActivityConfig
            {
                Name = $"New Config {Config.ActivityConfigs.Count + 1}"
            };
            Config.ActivityConfigs.Add(newConfig);

            if (string.IsNullOrEmpty(Config.ActiveConfigId))
            {
                Config.ActiveConfigId = newConfig.Id;
            }

            _tabStrip.Selected = newConfig;

            Config.Save();
        }

        ImGui.SameLine(recreatePos);

        if (ImGui.Button(RecreateText))
        {
            var defaults = ActivityConfig.GetDefaults();
            Config.ActivityConfigs.AddRange(defaults);

            if (string.IsNullOrEmpty(Config.ActiveConfigId) && defaults.Count > 0)
            {
                Config.ActiveConfigId = defaults[0].Id;
            }

            if (defaults.Count > 0)
            {
                _tabStrip.Selected = defaults[0];
            }

            Config.Save();
        }

        ImGui.SameLine();
        DrawDeleteAllButtons();

        if (Config.ActivityConfigs.Count == 0) return;

        if (_tabStrip.Draw(Config.ActivityConfigs))
        {
            _cachedConfigCount = -1;
            _pendingSave = true;
        }
        ImGui.Separator();
        DrawSingleActivityTab(_tabStrip.Selected!);
    }

    private void DrawDeleteAllButtons()
    {
        if (!_confirmDeleteAll)
        {
            using var red = ImRaii.PushColor(ImGuiCol.Text, Theme.Red);
            _confirmDeleteAll = ImGui.Button("Delete All##activityConfigsDeleteAll");
            return;
        }

        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Red))
        {
            if (ImGui.Button("Confirm delete all?##activityConfigsDeleteAllConfirm"))
            {
                Config.ActivityConfigs.Clear();
                Config.ActiveConfigId = string.Empty;
                Config.Save();
                _confirmDeleteAll = false;
            }
        }
        ImGui.SameLine();
        if (ImGui.Button("Cancel##activityConfigsDeleteAllCancel"))
        {
            _confirmDeleteAll = false;
        }
    }

    private void DrawSingleActivityTab(ActivityConfig activityConfig)
    {
        using var id = ImRaii.PushId(activityConfig.Id);
        using var indent = ImRaii.PushIndent(SectionIndent);

        if (DrawConfigActions(activityConfig)) return;

        DrawTemplateVariablesTable();

        var titleTemplate = activityConfig.TitleTemplate;
        var availableWidth = ImGui.GetContentRegionAvail().X;

        ImGui.TextColored(Theme.Muted, "TITLE TEMPLATE");
        var titleInputHeight = Math.Max(MinTitleInputHeight * ImGuiHelpers.GlobalScale, ImGui.GetContentRegionAvail().Y - _belowTitleInputHeight);
        if (DrawTemplateInput("###TitleTemplate",
                             ref titleTemplate,
                             new(availableWidth, titleInputHeight),
                             "Expects single line as output (max: 32 characters)\nSyntax reference available on https://github.com/scriban/scriban"))
        {
            activityConfig.TitleTemplate = titleTemplate;
            _pendingSave = true;
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            SaveIfPending();
        }

        var belowTitleInputStart = ImGui.GetCursorPosY();
        DrawTitleStyleSettings(activityConfig);
        ImGui.Spacing();
        _templatePreview.Draw(activityConfig, PlaybackState);
        _belowTitleInputHeight = ImGui.GetCursorPosY() - belowTitleInputStart;
    }

    private bool DrawConfigActions(ActivityConfig activityConfig)
    {
        var name = activityConfig.Name;
        var buttonSpacing = ImGui.GetStyle().ItemSpacing.X;
        var totalWidth = ImGuiHelper.ButtonWidth("Export") + ImGuiHelper.ButtonWidth("Import") + ImGuiHelper.ButtonWidth("Delete") + (buttonSpacing * 2);

        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - totalWidth - buttonSpacing);
        if (ImGui.InputTextWithHint("###Name", "Name", ref name, MAX_INPUT_LENGTH))
        {
            activityConfig.Name = name;
            _cachedConfigCount = -1;
            _pendingSave = true;
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            SaveIfPending();
        }

        ImGui.SameLine();
        if (ImGui.Button("Export###Export"))
        {
            ImGui.SetClipboardText(activityConfig.ExportToJson());
            Plugin.ChatGui.Print("✓ Config exported to clipboard!");
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Copy this config as JSON to clipboard for sharing");
        }

        ImGui.SameLine();
        if (ImGui.Button("Import###Import") && ImportOver(activityConfig))
        {
            return true;
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Replace this config with one from the clipboard (paste JSON)");
        }

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Red))
        {
            if (ImGui.Button("Delete###Delete"))
            {
                Config.ActivityConfigs.Remove(activityConfig);
                _tabStrip.Forget(activityConfig);
                if (Config.ActiveConfigId == activityConfig.Id && Config.ActivityConfigs.Count > 0)
                {
                    Config.ActiveConfigId = Config.ActivityConfigs[0].Id;
                }
                Config.Save();
                return true;
            }
        }

        return false;
    }

    private bool ImportOver(ActivityConfig activityConfig)
    {
        if (!ActivityConfig.TryImportFromJson(ImGui.GetClipboardText(), out var imported, out var error))
        {
            Plugin.ChatGui.PrintError($"✗ Import failed: {error}");
            return false;
        }

        imported!.Id = activityConfig.Id;
        imported.Name = $"{imported.Name} (Imported)";
        Config.ActivityConfigs[Config.ActivityConfigs.IndexOf(activityConfig)] = imported;
        _tabStrip.Forget(activityConfig);
        _tabStrip.Selected = imported;
        _cachedConfigCount = -1;
        Config.Save();
        Plugin.ChatGui.Print("✓ Config imported from clipboard!");
        return true;
    }

    private static void DrawTemplateVariablesTable()
    {
        if (!ImGui.CollapsingHeader("Available Template Variables###Properties")) return;

        using var table = ImRaii.Table("Properties", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable, new(ImGui.GetContentRegionAvail().X, VariablesTableHeight * ImGuiHelpers.GlobalScale));
        if (!table) return;

        ImGui.TableSetupColumn("Name###PropertyNames", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("Type###PropertyTypes", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableHeadersRow();

        foreach (var (name, kind) in TemplateVariables)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(name);
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(kind);
        }
    }

    private static bool DrawTemplateInput(string label, ref string template, Vector2 size, string validTooltip)
    {
        var changed = ImGui.InputTextMultiline(label, ref template, MAX_INPUT_LENGTH, size);

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(validTooltip);
        }
        return changed;
    }

    private void DrawTitleStyleSettings(ActivityConfig activityConfig)
    {
        var isPrefix = activityConfig.IsPrefix;
        if (ImGui.Checkbox("Prefix###Prefix", ref isPrefix))
        {
            activityConfig.IsPrefix = isPrefix;
            Config.Save();
        }

        ImGui.SameLine();

        var checkboxSize = new Vector2(ImGui.GetTextLineHeightWithSpacing(), ImGui.GetTextLineHeightWithSpacing());

        var color = activityConfig.Color;
        if (ImGuiHelper.DrawColorPicker("Color###Color", ref color, checkboxSize))
        {
            activityConfig.Color = color;
            Config.Save();
        }

        // Preset gradients handle glow internally in Honorific; show picker only for no-gradient or two-color.
        if (activityConfig.GradientColourSet == null || activityConfig.GradientColourSet == -1)
        {
            ImGui.SameLine();
            var glow = activityConfig.Glow;
            var glowLabel = activityConfig.GradientColourSet == -1
                ? "Color 1###GradColor1"
                : "Glow###Glow";
            if (ImGuiHelper.DrawColorPicker(glowLabel, ref glow, checkboxSize))
            {
                activityConfig.Glow = glow;
                Config.Save();
            }
        }

        if (!Config.IsHonorificSupporter)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("Gradient Glow (?)");
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("Gradient glow styles are available for Ko-fi supporters.\nEnable the Supporter option in the Account tab to unlock.");
        }
        else
        {
            ImGui.Spacing();
            if (ImGui.CollapsingHeader("Gradient Glow###CollapsingGradient"))
            {
                using var indent = ImRaii.PushIndent(SectionIndent);
                DrawGradientSettings(activityConfig, checkboxSize);
            }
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
            Config.Save();
        }

        if (activityConfig.GradientColourSet == -1)
        {
            var color3 = activityConfig.Color3;
            if (ImGuiHelper.DrawColorPicker("Color 2###GradColor2", ref color3, checkboxSize))
            {
                activityConfig.Color3 = color3;
                Config.Save();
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
            -1 => "Two Color",
            var i => GradientPresets.GetName(i!.Value)
        };

        ImGui.SetNextItemWidth(GradientComboWidth * ImGuiHelpers.GlobalScale);
        using var combo = ImRaii.Combo("###Gradient", currentLabel);
        if (!combo) return;

        if (ImGui.Selectable("None", activityConfig.GradientColourSet == null))
        {
            activityConfig.GradientColourSet = null;
            activityConfig.GradientAnimationStyle = null;
            Config.Save();
        }

        if (ImGui.Selectable("Two Color", activityConfig.GradientColourSet == -1))
        {
            activityConfig.GradientColourSet = -1;
            activityConfig.GradientAnimationStyle ??= GradientAnimationStyle.Wave;
            activityConfig.Glow ??= new Vector3(0.81f, 0.35f, 0.82f);
            activityConfig.Color3 ??= new Vector3(1f, 0.84f, 0f);
            Config.Save();
        }

        ImGui.Separator();

        for (var i = 0; i < GradientPresets.NumPresets; i++)
        {
            if (ImGui.Selectable(GradientPresets.GetName(i), activityConfig.GradientColourSet == i))
            {
                activityConfig.GradientColourSet = i;
                activityConfig.GradientAnimationStyle ??= GradientAnimationStyle.Wave;
                Config.Save();
            }
        }
    }

    private async Task StartSpotifyAuth()
    {
        _authInProgress = true;
        _authFailed = false;
        _pasteRejected = false;
        _pastedCallbackUrl = string.Empty;
        try
        {
            var success = await SpotifyAuthenticator.AuthenticateAsync().ConfigureAwait(false);
            _authFailed = !success;
            if (success)
            {
                SpotifyPollingService.ResetClient();
            }
        }
        finally
        {
            _authInProgress = false;
        }
    }
}
