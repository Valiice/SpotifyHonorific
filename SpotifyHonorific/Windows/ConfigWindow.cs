using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Authentication;
using SpotifyHonorific.Core;
using SpotifyHonorific.Gradient;
using SpotifyHonorific.Updaters;
using SpotifyHonorific.Utils;
using Dalamud.Bindings.ImGui;
using System.Numerics;
using Scriban;
using Scriban.Helpers;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SpotifyHonorific.Windows;

public class ConfigWindow : Window
{
    private const int SPOTIFY_CLIENT_ID_MAX_LENGTH = 100;
    private const ushort MAX_INPUT_LENGTH = ushort.MaxValue;
    private const float SectionIndent = 10;
    private const float FilterInputHeight = 50;
    private const float MinTitleInputHeight = 120;
    private const float VariablesTableHeight = 200;
    private const float GradientComboWidth = 160;
    private const float AnimationComboWidth = 100;
    private const float TabSlideSpeed = 18;
    private const double ValidationRefreshSeconds = 0.5;
    private const string BlankTabName = "(Blank)";

    private const string CloseHint = "Hide. /spotifyhonorific config brings it back.";
    private const string SetupInstructions =
        "Instructions:\n" +
        "1. Go to the Spotify Developer Dashboard (developer.spotify.com/dashboard).\n" +
        "2. Create a new App.\n" +
        "3. Note the Client ID and paste it here.\n" +
        "4. In your Spotify App settings, click 'Edit Settings'.\n" +
        "5. Add 'http://127.0.0.1:5000/callback' to your Redirect URIs.\n" +
        "6. Click the 'Add' button, then click the 'Save' button at the bottom.\n" +
        "7. Click the 'Authenticate with Spotify' button (here) to log in.";

    private static readonly string Title = "Spotify Honorific".ToUpperInvariant();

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
    private List<string> _validationErrors = [];
    private int _validatedRevision = -1;
    private double _validatedAt;
    private int _issueCount;
    private string _issueLabel = string.Empty;
    private float _belowTitleInputHeight;
    private readonly Dictionary<ActivityConfig, float> _tabX = [];
    private ActivityConfig? _selectedConfig;
    private ActivityConfig? _draggedConfig;
    private float _dragGrabOffset;
    private bool _pendingSave;
    private bool _authInProgress;
    private string _nerdStatsCache = string.Empty;
    private DateTime _nerdStatsBuiltAt = DateTime.MinValue;

    private const string RecreateText = "Recreate Defaults";
    private static readonly (string Name, string Type)[] ContextVariables = Array.ConvertAll(
        typeof(UpdaterContext).GetProperties(),
        property => ($"Context.{property.Name}", property.PropertyType.ScriptPrettyName()));
    private static readonly GradientAnimationStyle[] AnimationStyles = [GradientAnimationStyle.Wave, GradientAnimationStyle.Pulse, GradientAnimationStyle.Static];
    private static readonly string[] AnimationStyleNames = ["Wave", "Pulse", "Static"];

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
        var showAccount = Theme.Header(Title, ref open, CloseHint);
        IsOpen = open;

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
        }
    }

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

    private void DrawPersistentHeader()
    {
        var enabled = Config.Enabled;
        if (ImGui.Checkbox("Enabled##enabled", ref enabled))
        {
            Config.Enabled = enabled;
            Config.Save();
        }
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Toggles the plugin on or off. When off, no Spotify polling is performed\nand no title updates are sent to Honorific.");
        }

    }

    private void DrawAccountTab()
    {
        DrawSpotifySetup();
        ImGui.Spacing();
        var enableNotifications = Config.EnableNotifications;
        if (ImGui.Checkbox("Notifications##notifications", ref enableNotifications))
        {
            Config.EnableNotifications = enableNotifications;
            Config.Save();
        }
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Shows a periodic warning notification when the plugin is enabled\nbut Spotify is not authenticated.");
        }

        ImGui.Spacing();
        var enableDebugLogging = Config.EnableDebugLogging;
        if (ImGui.Checkbox("Debug Logging##debugLogging", ref enableDebugLogging))
        {
            Config.EnableDebugLogging = enableDebugLogging;
            Config.Save();
        }
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Prints detailed status information to the FFXIV plugin log (open with /xllog).\nThis is very spammy and should be kept off unless you are debugging.");
        }

        ImGui.Spacing();
        var debugTrace = Config.DebugTrace;
        if (ImGui.Checkbox("Debug trace##debugTrace", ref debugTrace))
        {
            Config.DebugTrace = Diagnostics.Enabled = debugTrace;
            Config.Save();
            Diagnostics.Event("trace enabled");
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Records what the plugin sees and decides, for troubleshooting.\nThe file stays on this computer and contains nearby players' names and titles.");
        }

        ImGui.Spacing();
        var isSupporter = Config.IsHonorificSupporter;
        if (ImGui.Checkbox("Supporter##supporter", ref isSupporter))
        {
            Config.IsHonorificSupporter = isSupporter;
            Config.Save();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Tick this if you support Honorific on Ko-fi.\nUnlocks gradient glow styles (supporter-only feature in Honorific).");

        ImGui.Spacing();
        var rateLimitProtection = Config.RateLimitProtection;
        if (ImGui.Checkbox("Rate limit protection##rateLimitProtection", ref rateLimitProtection))
        {
            Config.RateLimitProtection = rateLimitProtection;
            Config.Save();
        }
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Checks Spotify less often to avoid Spotify's rate limits.\nTitle updates may lag a few seconds behind track changes.\nTurns itself on automatically if Spotify rate limits you.\nRecommended if you listen to music all day.");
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
            Config.Validate(out _validationErrors);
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

        if (ImGui.InputText("Spotify Client ID", ref _spotifyClientIdBuffer, SPOTIFY_CLIENT_ID_MAX_LENGTH))
        {
            Config.SpotifyClientId = _spotifyClientIdBuffer;
            _pendingSave = true;
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            SaveIfPending();
        }

        DrawAuthenticateButton();

        ImGui.SameLine();
        DrawAuthenticationState();
    }

    private void DrawAuthenticateButton()
    {
        using var disabled = ImRaii.Disabled(_authInProgress);
        if (ImGui.Button("Authenticate with Spotify") && !Config.SpotifyClientId.IsNullOrWhitespace())
        {
            _ = StartSpotifyAuth();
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
            ? ButtonWidth("Confirm delete all?") + spacing + ButtonWidth("Cancel")
            : ButtonWidth("Delete All");
        var recreatePos = ImGui.GetContentRegionMax().X - ButtonWidth(RecreateText) - spacing - deleteWidth;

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

            _selectedConfig = newConfig;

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
                _selectedConfig = defaults[0];
            }

            Config.Save();
        }

        ImGui.SameLine();
        if (_confirmDeleteAll)
        {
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
        else
        {
            using (ImRaii.PushColor(ImGuiCol.Text, Theme.Red))
            {
                if (ImGui.Button("Delete All##activityConfigsDeleteAll"))
                {
                    _confirmDeleteAll = true;
                }
            }
        }

        if (Config.ActivityConfigs.Count == 0) return;

        DrawConfigTabStrip();
        ImGui.Separator();
        DrawSingleActivityTab(_selectedConfig!);
    }

    // ImGui's reorderable tabs snap, so this strip is hand-drawn: the held tab follows the mouse and the others slide aside.
    private void DrawConfigTabStrip()
    {
        var configs = Config.ActivityConfigs;
        if (_selectedConfig == null || !configs.Contains(_selectedConfig)) _selectedConfig = configs[^1];
        if (_tabX.Count > configs.Count) _tabX.Clear();
        if (_draggedConfig != null && (!ImGui.IsMouseDown(ImGuiMouseButton.Left) || !configs.Contains(_draggedConfig))) _draggedConfig = null;

        var origin = ImGui.GetCursorScreenPos();
        var stripWidth = ImGui.GetContentRegionAvail().X;
        var height = ImGui.GetFrameHeight();
        var gap = ImGui.GetStyle().ItemInnerSpacing.X;
        var ease = 1f - MathF.Exp(-TabSlideSpeed * ImGui.GetIO().DeltaTime);

        Span<float> widths = stackalloc float[configs.Count];
        for (var slot = 0; slot < widths.Length; slot++)
        {
            widths[slot] = TabWidth(configs[ListIndex(slot)]);
        }
        var shrunk = TabStripLayout.ShrinkToFit(widths, stripWidth, gap);

        // A drag that starts while the tabs below are drawn takes effect next frame, so this frame keeps one consistent answer.
        var dragged = _draggedConfig;
        var draggedSlot = dragged == null ? TabStripLayout.NoSwap : ListIndex(configs.IndexOf(dragged));
        var draggedX = 0f;
        if (dragged != null)
        {
            draggedX = Math.Clamp(ImGui.GetMousePos().X - _dragGrabOffset, origin.X, Math.Max(origin.X, origin.X + stripWidth - widths[draggedSlot]));
            var targetSlot = TabStripLayout.SwapTarget(widths, draggedSlot, draggedX - origin.X, gap);
            if (targetSlot != TabStripLayout.NoSwap)
            {
                SwapTabs(draggedSlot, targetSlot, widths);
                draggedSlot = targetSlot;
            }
        }

        var slotX = origin.X;
        for (var slot = 0; slot < widths.Length; slot++)
        {
            var config = configs[ListIndex(slot)];
            if (config != dragged)
            {
                var x = _tabX.TryGetValue(config, out var current) ? current + ((slotX - current) * ease) : slotX;
                _tabX[config] = x;
                DrawConfigTab(config, new Vector2(x, origin.Y), new Vector2(widths[slot], height), shrunk);
            }
            slotX += widths[slot] + gap;
        }

        if (dragged != null)
        {
            _tabX[dragged] = draggedX;
            DrawConfigTab(dragged, new Vector2(draggedX, origin.Y), new Vector2(widths[draggedSlot], height), shrunk);
        }

        ImGui.SetCursorScreenPos(origin);
        ImGui.Dummy(new Vector2(stripWidth, height));
    }

    // Tabs show the config list back to front, newest on the left, so a slot and a list index mirror each other.
    private int ListIndex(int slot) => Config.ActivityConfigs.Count - 1 - slot;

    private void SwapTabs(int slotA, int slotB, Span<float> widths)
    {
        var configs = Config.ActivityConfigs;
        var a = ListIndex(slotA);
        var b = ListIndex(slotB);
        (configs[a], configs[b]) = (configs[b], configs[a]);
        (widths[slotA], widths[slotB]) = (widths[slotB], widths[slotA]);
        _cachedConfigCount = -1;
        _pendingSave = true;
    }

    private void DrawConfigTab(ActivityConfig config, Vector2 position, Vector2 size, bool shrunk)
    {
        using var id = ImRaii.PushId(config.GetHashCode());
        ImGui.SetCursorScreenPos(position);
        ImGui.InvisibleButton("configTab", size);

        if (ImGui.IsItemActivated())
        {
            _selectedConfig = config;
            _dragGrabOffset = ImGui.GetMousePos().X - position.X;
        }
        if (_draggedConfig == null && ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
        {
            _draggedConfig = config;
        }

        var fill = config == _selectedConfig ? Theme.Pressed : ImGui.IsItemHovered() ? Theme.Hover : Vector4.Zero;
        var draw = ImGui.GetWindowDrawList();
        var style = ImGui.GetStyle();
        if (config == _draggedConfig)
        {
            draw.AddRectFilled(position, position + size, ImGui.GetColorU32(Theme.Background with { W = 1f }), style.FrameRounding);
        }
        draw.AddRectFilled(position, position + size, ImGui.GetColorU32(fill), style.FrameRounding);
        draw.PushClipRect(position, position + size - new Vector2(style.FramePadding.X, 0), true);
        draw.AddText(position + style.FramePadding, ImGui.GetColorU32(ImGuiCol.Text), TabLabel(config));
        draw.PopClipRect();

        if (shrunk && _draggedConfig == null && ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(TabLabel(config));
        }
    }

    private static float ButtonWidth(string label) => ImGui.CalcTextSize(label).X + (ImGui.GetStyle().FramePadding.X * 2);

    private static string TabLabel(ActivityConfig config) => string.IsNullOrWhiteSpace(config.Name) ? BlankTabName : config.Name;

    private static float TabWidth(ActivityConfig config) => ButtonWidth(TabLabel(config));

    private void DrawSingleActivityTab(ActivityConfig activityConfig)
    {
        using var id = ImRaii.PushId(activityConfig.Id);
        var name = activityConfig.Name;

        ImGui.Indent(SectionIndent * ImGuiHelpers.GlobalScale);

        var buttonSpacing = ImGui.GetStyle().ItemSpacing.X;
        var totalWidth = ButtonWidth("Export") + ButtonWidth("Import") + ButtonWidth("Delete") + (buttonSpacing * 2);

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
            var json = activityConfig.ExportToJson();
            ImGui.SetClipboardText(json);
            Plugin.ChatGui.Print("✓ Config exported to clipboard!");
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Copy this config as JSON to clipboard for sharing");
        }

        ImGui.SameLine();
        if (ImGui.Button("Import###Import"))
        {
            var clipboardText = ImGui.GetClipboardText();
            if (ActivityConfig.TryImportFromJson(clipboardText, out var importedConfig, out var error))
            {
                importedConfig!.Name = $"{importedConfig.Name} (Imported)";
                activityConfig.Name = importedConfig.Name;
                activityConfig.TypeName = importedConfig.TypeName;
                activityConfig.FilterTemplate = importedConfig.FilterTemplate;
                activityConfig.TitleTemplate = importedConfig.TitleTemplate;
                activityConfig.IsPrefix = importedConfig.IsPrefix;
                activityConfig.Color = importedConfig.Color;
                activityConfig.Glow = importedConfig.Glow;
                activityConfig.GradientColourSet = importedConfig.GradientColourSet;
                activityConfig.GradientAnimationStyle = importedConfig.GradientAnimationStyle;
                activityConfig.Color3 = importedConfig.Color3;
                _cachedConfigCount = -1;
                Config.Save();
                Plugin.ChatGui.Print("✓ Config imported from clipboard!");
            }
            else
            {
                Plugin.ChatGui.PrintError($"✗ Import failed: {error}");
            }
        }
        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Import config from clipboard (paste JSON)");
        }

        ImGui.SameLine();
        using (ImRaii.PushColor(ImGuiCol.Text, Theme.Red))
        {
            if (ImGui.Button("Delete###Delete"))
            {
                Config.ActivityConfigs.Remove(activityConfig);
                _tabX.Remove(activityConfig);
                if (Config.ActiveConfigId == activityConfig.Id && Config.ActivityConfigs.Count > 0)
                {
                    Config.ActiveConfigId = Config.ActivityConfigs[0].Id;
                }
                Config.Save();
            }
        }

        DrawTemplateVariablesTable();

        var filterTemplate = activityConfig.FilterTemplate;
        var titleTemplate = activityConfig.TitleTemplate;
        var availableWidth = ImGui.GetContentRegionAvail().X;

        ImGui.TextColored(Theme.Muted, "FILTER TEMPLATE");
        if (DrawTemplateInput("###FilterTemplate",
                             ref filterTemplate,
                             new(availableWidth, FilterInputHeight * ImGuiHelpers.GlobalScale),
                             "Expects parsable boolean as output if provided\nSyntax reference available on https://github.com/scriban/scriban"))
        {
            activityConfig.FilterTemplate = filterTemplate;
            _pendingSave = true;
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            SaveIfPending();
        }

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

        // The title editor takes whatever height is left, so it needs last frame's size of everything under it.
        var belowTitleInputStart = ImGui.GetCursorPosY();
        DrawTitleStyleSettings(activityConfig);
        ImGui.Spacing();
        _templatePreview.Draw(activityConfig, PlaybackState);
        _belowTitleInputHeight = ImGui.GetCursorPosY() - belowTitleInputStart;

        ImGui.Unindent(SectionIndent * ImGuiHelpers.GlobalScale);
    }

    internal static bool? EvaluateFilterTemplate(string filterTemplate, object track)
    {
        if (string.IsNullOrWhiteSpace(filterTemplate))
            return null;

        try
        {
            var template = Template.Parse(filterTemplate);
            if (template.HasErrors)
                return false;

            var result = template.Render(new { Activity = track }, member => member.Name).Trim();
            return bool.TryParse(result, out var b) ? b : (bool?)false;
        }
        catch
        {
            return false;
        }
    }

    private static void DrawTemplateVariablesTable()
    {
        if (!ImGui.CollapsingHeader("Available Template Variables###Properties")) return;

        if (ImGui.BeginTable("Properties", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable, new(ImGui.GetContentRegionAvail().X, VariablesTableHeight * ImGuiHelpers.GlobalScale)))
        {
            ImGui.TableSetupColumn("Name###PropertyNames", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableSetupColumn("Type###PropertyTypes", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();

            ImGui.TableNextRow(); ImGui.TableNextColumn(); ImGui.Text("Activity.Name"); ImGui.TableNextColumn(); ImGui.Text("System.String");
            ImGui.TableNextRow(); ImGui.TableNextColumn(); ImGui.Text("Activity.Artists"); ImGui.TableNextColumn(); ImGui.Text("System.Collections.Generic.List<SimpleArtist>");
            ImGui.TableNextRow(); ImGui.TableNextColumn(); ImGui.Text("Activity.Artists[0].Name"); ImGui.TableNextColumn(); ImGui.Text("System.String");
            ImGui.TableNextRow(); ImGui.TableNextColumn(); ImGui.Text("Activity.Album.Name"); ImGui.TableNextColumn(); ImGui.Text("System.String");
            ImGui.TableNextRow(); ImGui.TableNextColumn(); ImGui.Text("Activity.DurationMs"); ImGui.TableNextColumn(); ImGui.Text("System.Int32");
            ImGui.TableNextRow(); ImGui.TableNextColumn(); ImGui.Text("Activity.ProgressMs"); ImGui.TableNextColumn(); ImGui.Text("System.Int32");
            ImGui.TableNextRow(); ImGui.TableNextColumn(); ImGui.Text("Activity.Popularity"); ImGui.TableNextColumn(); ImGui.Text("System.Int32");

            foreach (var (variable, type) in ContextVariables)
            {
                if (ImGui.TableNextColumn())
                {
                    ImGui.Text(variable);
                }
                if (ImGui.TableNextColumn())
                {
                    ImGui.Text(type);
                }
            }

            ImGui.EndTable();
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
        var currentLabel = activityConfig.GradientColourSet switch
        {
            null => "None",
            -1   => "Two Color",
            var i => GradientPresets.GetName(i!.Value)
        };

        ImGui.SetNextItemWidth(GradientComboWidth * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("###Gradient", currentLabel))
        {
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

            ImGui.EndCombo();
        }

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

    private async Task StartSpotifyAuth()
    {
        _authInProgress = true;
        try
        {
            var success = await SpotifyAuthenticator.AuthenticateAsync().ConfigureAwait(false);
            if (success)
            {
                // Drop the cached client so the next API call refreshes with
                // the new grant immediately, without this, re-authenticating
                // (e.g. to pick up a newly added scope) keeps serving the old
                // access token for up to another 55 minutes.
                SpotifyPollingService.ResetClient();
            }
        }
        finally
        {
            _authInProgress = false;
        }
    }
}
