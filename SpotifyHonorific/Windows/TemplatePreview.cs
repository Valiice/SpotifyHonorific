using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Scriban;
using SpotifyAPI.Web;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Updaters;
using SpotifyHonorific.Utils;
using System;
using System.Diagnostics;
using System.Numerics;

namespace SpotifyHonorific.Windows;

// Rendering a template is too slow to do every frame, so the result is kept until its inputs change or a live track's progress moves on.
internal sealed class TemplatePreview
{
    private const double RefreshSeconds = 0.25;
    private const float Indent = 10;
    private static readonly string OverLengthWarning =
        $"⚠ Title is over {TitleRenderingService.MAX_TITLE_LENGTH} characters and will be cut short. Use 'string.truncate' to choose where.";

    private const string MockName = "Never Gonna Give You Up";
    private const string MockArtist = "Rick Astley";
    private const string MockAlbum = "Whenever You Need Somebody";
    private const int MockDurationMs = 213000;

    private static readonly FullTrack SpotifyMockTrack = new()
    {
        Id = "4PTG3Z6ehGkBFwjybzWkR8",
        Uri = "spotify:track:4PTG3Z6ehGkBFwjybzWkR8",
        Name = MockName,
        Artists = [new SimpleArtist { Name = MockArtist, Id = "0gxyHStUsqpMadRV0Di1Qt", ExternalUrls = new() { ["spotify"] = "https://open.spotify.com/artist/0gxyHStUsqpMadRV0Di1Qt" } }],
        Album = new SimpleAlbum
        {
            Name = MockAlbum,
            AlbumType = "album",
            ReleaseDate = "1987-11-12",
            TotalTracks = 10,
            Images = [new Image { Url = string.Empty }],
            Artists = [new SimpleArtist { Name = MockArtist }],
            ExternalUrls = new() { ["spotify"] = "https://open.spotify.com/album/6eUW0wxWtzkFdaEFsTJto6" },
        },
        DurationMs = MockDurationMs,
        TrackNumber = 1,
        DiscNumber = 1,
        ExternalUrls = new() { ["spotify"] = "https://open.spotify.com/track/4PTG3Z6ehGkBFwjybzWkR8" },
        PreviewUrl = string.Empty,
    };

    private static readonly FullTrack LocalMockTrack = LocalMediaSource.ToTrack(new MediaTrack(
        "Spotify.exe", MockName, [MockArtist], MockAlbum, TimeSpan.Zero, TimeSpan.FromMilliseconds(MockDurationMs), DateTimeOffset.UnixEpoch));

    private FullTrack? _track;
    private string _titleSource = string.Empty;
    private Template? _titleTemplate;
    private double _renderedAt;
    private bool _failedSlowly;

    private string? _error;
    private string _title = string.Empty;
    private string _lengthLabel = string.Empty;
    private bool _fits;
    private bool _isMock;

    public void Draw(ActivityConfig config, PlaybackState playbackState, bool usesLocalMedia)
    {
        ImGui.Separator();
        ImGui.TextColored(Theme.Muted, "LIVE PREVIEW");
        ImGui.Spacing();
        using var indent = ImRaii.PushIndent(Indent);

        Refresh(config, playbackState, usesLocalMedia, ImGui.GetTime());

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

    internal void Refresh(ActivityConfig config, PlaybackState playbackState, bool usesLocalMedia, double now)
    {
        var isMock = playbackState.CurrentTrack == null;
        var track = playbackState.CurrentTrack ?? (usesLocalMedia ? LocalMockTrack : SpotifyMockTrack);
        if (_failedSlowly && config.TitleTemplate == _titleSource && Updater.TrackKey(track) == Updater.TrackKey(_track!)) return;

        var inputsUnchanged = ReferenceEquals(track, _track)
            && config.TitleTemplate == _titleSource;
        var progressMoves = !isMock && playbackState.TrackStartedAt != null && TemplateHelper.UsesProgress(config.TitleTemplate);
        if (inputsUnchanged && (!progressMoves || now - _renderedAt < RefreshSeconds)) return;

        if (_titleTemplate == null || config.TitleTemplate != _titleSource)
        {
            _titleTemplate = Template.Parse(config.TitleTemplate);
        }

        _track = track;
        _titleSource = config.TitleTemplate;
        _renderedAt = now;
        _isMock = isMock;
        _failedSlowly = false;

        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            Render(track, playbackState);
        }
        catch (Exception ex)
        {
            _failedSlowly = TitleRenderingService.IsSlowFailure(ex, Stopwatch.GetElapsedTime(startedAt));
            _error = $"Preview Error: {ex.Message}";
        }
    }

    private void Render(FullTrack track, PlaybackState playbackState)
    {
        if (_titleTemplate!.HasErrors)
        {
            _error = $"Template Error: {TemplateHelper.GetTemplateErrors(_titleTemplate)}";
            return;
        }

        var context = new UpdaterContext { SecsElapsed = 0, TrackStartedAt = _isMock ? null : playbackState.TrackStartedAt };
        var activity = TitleRenderingService.CreateActivity(track, context);
        var title = TitleRenderingService.Render(_titleTemplate, activity, context);

        _error = null;
        if (title == _title && _lengthLabel.Length > 0) return;

        _title = title;
        _fits = title.Length <= TitleRenderingService.MAX_TITLE_LENGTH;
        _lengthLabel = $"{title.Length}/{TitleRenderingService.MAX_TITLE_LENGTH}";
    }
}
