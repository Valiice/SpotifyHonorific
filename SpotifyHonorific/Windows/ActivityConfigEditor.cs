using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin.Services;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Utils;
using System;
using System.Numerics;

namespace SpotifyHonorific.Windows;

internal sealed class ActivityConfigEditor
{
    internal const float SectionIndent = 10;
    private const ushort MAX_INPUT_LENGTH = ushort.MaxValue;
    private const float MinTitleInputHeight = 120;
    private const float VariablesTableHeight = 200;
    private const string RecreateText = "Recreate Defaults";
    private static readonly string TitleTemplateTooltip =
        $"Expects single line as output (max: {TitleRenderingService.MAX_TITLE_LENGTH} characters)\nSyntax reference available on https://github.com/scriban/scriban";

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

    private readonly Config _config;
    private readonly PlaybackState _playbackState;
    private readonly IChatGui _chatGui;
    private readonly PendingSave _pendingSave;
    private readonly TitleStyleEditor _titleStyleEditor;
    private readonly TemplatePreview _templatePreview = new();
    private readonly ConfigTabStrip _tabStrip = new();

    private string[] _configNames = [];
    private int _configNamesRevision = -1;
    private bool _configNamesStale = true;
    private bool _confirmDeleteAll;
    private float _belowTitleInputHeight;

    private ActivityConfig? _warningConfig;
    private string? _warningTemplate;
    private string? _warningName;
    private string? _warningText;

    public ActivityConfigEditor(Config config, ImGuiHelper imGuiHelper, PlaybackState playbackState, IChatGui chatGui, PendingSave pendingSave)
    {
        _config = config;
        _playbackState = playbackState;
        _chatGui = chatGui;
        _pendingSave = pendingSave;
        _titleStyleEditor = new TitleStyleEditor(config, imGuiHelper);
    }

    public void Draw()
    {
        DrawActiveConfigSelector();
        ImGui.Spacing();
        DrawActivityConfigTabs();
    }

    private void DrawActiveConfigSelector()
    {
        if (_config.ActivityConfigs.Count == 0)
        {
            ImGui.TextColored(Theme.Red, "No configs available. Create one below.");
            return;
        }

        ImGui.Text("Active Config:");
        ImGui.SameLine();

        if (_configNamesStale || _configNamesRevision != _config.Revision)
        {
            _configNames = new string[_config.ActivityConfigs.Count];
            for (var i = 0; i < _configNames.Length; i++)
            {
                _configNames[i] = _config.ActivityConfigs[i].DisplayName();
            }
            _configNamesRevision = _config.Revision;
            _configNamesStale = false;
        }

        var currentIndex = ValidationHelper.FindActiveConfigIndex(_config.ActivityConfigs, _config.ActiveConfigId);

        if (ImGui.Combo("##activeConfig", ref currentIndex, _configNames, _configNames.Length))
        {
            _config.ActiveConfigId = _config.ActivityConfigs[currentIndex].Id;
            _config.Save();
        }

        ImGuiHelper.HelpMarker("Select which config template to use when a song is playing.\nCreate additional configs in the tabs below for different styles.");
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
                Name = $"New Config {_config.ActivityConfigs.Count + 1}"
            };
            _config.AddConfigs([newConfig]);
            _tabStrip.Selected = newConfig;
            _config.Save();
        }

        ImGui.SameLine(recreatePos);

        if (ImGui.Button(RecreateText))
        {
            var defaults = ActivityConfig.GetDefaults();
            _config.AddConfigs(defaults);
            _tabStrip.Selected = defaults[0];
            _config.Save();
        }

        ImGui.SameLine();
        DrawDeleteAllButtons();

        if (_config.ActivityConfigs.Count == 0) return;

        if (_tabStrip.Draw(_config))
        {
            _configNamesStale = true;
            _pendingSave.Mark();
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
                _config.RemoveAllConfigs();
                _config.Save();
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
        if (DrawTemplateInput("###TitleTemplate", ref titleTemplate, new(availableWidth, titleInputHeight), TitleTemplateTooltip))
        {
            activityConfig.TitleTemplate = titleTemplate;
            _pendingSave.Mark();
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            _pendingSave.Flush();
        }

        var belowTitleInputStart = ImGui.GetCursorPosY();
        DrawEmptyFieldsWarning(activityConfig);
        _titleStyleEditor.Draw(activityConfig);
        ImGui.Spacing();
        _templatePreview.Draw(activityConfig, _playbackState, _config.UsesLocalMedia);
        _belowTitleInputHeight = ImGui.GetCursorPosY() - belowTitleInputStart;
    }

    private void DrawEmptyFieldsWarning(ActivityConfig activityConfig)
    {
        if (!_config.UsesLocalMedia) return;
        if (!ReferenceEquals(_warningConfig, activityConfig) || !ReferenceEquals(_warningTemplate, activityConfig.TitleTemplate) || !ReferenceEquals(_warningName, activityConfig.Name))
        {
            var text = LocalMediaTemplateCheck.EmptyFieldsWarning(activityConfig.TitleTemplate);
            _warningConfig = activityConfig;
            _warningTemplate = activityConfig.TitleTemplate;
            _warningName = activityConfig.Name;
            _warningText = text == null ? null : $"This template {text}";
        }
        if (_warningText != null) ImGuiHelper.TextWarning(_warningText);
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
            _configNamesStale = true;
            _pendingSave.Mark();
        }
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            _pendingSave.Flush();
        }

        ImGui.SameLine();
        if (ImGui.Button("Export###Export"))
        {
            ImGui.SetClipboardText(activityConfig.ExportToJson());
            _chatGui.Print("✓ Config exported to clipboard!");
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
                _config.RemoveConfig(activityConfig);
                _tabStrip.Forget(activityConfig);
                _config.Save();
                return true;
            }
        }

        return false;
    }

    private bool ImportOver(ActivityConfig activityConfig)
    {
        if (!ActivityConfig.TryImportFromJson(ImGui.GetClipboardText(), out var imported, out var error))
        {
            _chatGui.PrintError($"✗ Import failed: {error}");
            return false;
        }

        imported!.Id = activityConfig.Id;
        imported.Name = $"{imported.Name} (Imported)";
        _config.ReplaceConfig(activityConfig, imported);
        _tabStrip.Forget(activityConfig);
        _tabStrip.Selected = imported;
        _config.Save();
        _chatGui.Print("✓ Config imported from clipboard!");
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

    private static bool DrawTemplateInput(string label, ref string template, Vector2 size, string tooltip)
    {
        var changed = ImGui.InputTextMultiline(label, ref template, MAX_INPUT_LENGTH, size);

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(tooltip);
        }
        return changed;
    }
}
