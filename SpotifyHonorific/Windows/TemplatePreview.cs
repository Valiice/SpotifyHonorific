using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Scriban;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Updaters;
using SpotifyHonorific.Utils;
using System;
using System.Numerics;

namespace SpotifyHonorific.Windows;

// Rendering a template is too slow to do every frame, so the result is kept until its inputs change or it is due for a refresh.
internal sealed class TemplatePreview
{
    private const double RefreshSeconds = 0.25;
    private const float Indent = 10;
    private static readonly string OverLengthWarning =
        $"⚠ Title is over {TitleRenderingService.MAX_TITLE_LENGTH} characters and will be cut short. Use 'string.truncate' to choose where.";

    private static readonly object MockTrack = new
    {
        Name = "Never Gonna Give You Up",
        Artists = new[]
        {
            new { Name = "Rick Astley" }
        },
        Album = new { Name = "Whenever You Need Somebody" },
        DurationMs = 213000,
        Popularity = 85
    };

    private ActivityConfig? _config;
    private object? _track;
    private string _titleSource = string.Empty;
    private Template? _titleTemplate;
    private double _renderedAt;

    private string? _error;
    private string _title = string.Empty;
    private string _lengthLabel = string.Empty;
    private bool _fits;
    private bool _isMock;

    public void Draw(ActivityConfig config, PlaybackState playbackState)
    {
        ImGui.Separator();
        ImGui.TextColored(Theme.Muted, "LIVE PREVIEW");
        ImGui.Spacing();
        using var indent = ImRaii.PushIndent(Indent);

        Refresh(config, playbackState);

        if (_error != null)
        {
            ImGuiHelper.TextError(_error);
        }
        else
        {
            DrawResult(config);
        }
    }

    private void DrawResult(ActivityConfig config)
    {
        ImGui.Text("Result:");
        ImGui.SameLine();
        ImGui.TextColored(new Vector4(config.Color ?? Vector3.One, 1), _title);

        ImGui.SameLine();
        Theme.Pill(_lengthLabel, _fits ? Theme.Green : Theme.Red);

        if (_isMock)
        {
            ImGui.SameLine();
            Theme.Pill("mock", Theme.Muted, "Nothing is playing, so this uses a sample track.");
        }

        if (!_fits)
        {
            ImGuiHelper.TextWarning(OverLengthWarning);
        }
    }

    private void Refresh(ActivityConfig config, PlaybackState playbackState)
    {
        var track = (object?)playbackState.CurrentTrack ?? MockTrack;
        var now = ImGui.GetTime();
        var inputsUnchanged = ReferenceEquals(config, _config)
            && ReferenceEquals(track, _track)
            && config.TitleTemplate == _titleSource;
        if (inputsUnchanged && (!TemplateHelper.IsTimeDependent(config) || now - _renderedAt < RefreshSeconds)) return;

        if (_titleTemplate == null || config.TitleTemplate != _titleSource)
        {
            _titleTemplate = Template.Parse(config.TitleTemplate);
        }

        _config = config;
        _track = track;
        _titleSource = config.TitleTemplate;
        _renderedAt = now;
        _isMock = ReferenceEquals(track, MockTrack);

        try
        {
            Render(track, playbackState);
        }
        catch (Exception ex)
        {
            _error = $"Preview Error: {ex.Message}";
        }
    }

    private void Render(object track, PlaybackState playbackState)
    {
        if (_titleTemplate!.HasErrors)
        {
            _error = $"Template Error: {TemplateHelper.GetTemplateErrors(_titleTemplate)}";
            return;
        }

        var context = new UpdaterContext { SecsElapsed = 0, TrackStartedAt = _isMock ? null : playbackState.TrackStartedAt };
        var activity = TitleRenderingService.CreateActivity(track, context);
        var title = _titleTemplate.Render(new { Activity = activity, Context = context }, member => member.Name);

        _error = null;
        if (title == _title && _lengthLabel.Length > 0) return;

        _title = title;
        _fits = title.Length <= TitleRenderingService.MAX_TITLE_LENGTH;
        _lengthLabel = $"{title.Length}/{TitleRenderingService.MAX_TITLE_LENGTH}";
    }
}
