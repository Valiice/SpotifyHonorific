using Dalamud.Plugin.Services;
using Newtonsoft.Json;
using Scriban;
using Scriban.Runtime;
using SpotifyAPI.Web;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Updaters;
using System;
using System.Collections.Generic;

namespace SpotifyHonorific.Core;

public class TitleRenderingService
{
    internal const ushort MAX_TITLE_LENGTH = 32;

    private readonly TemplateCache _templateCache;
    private readonly IPluginLog _pluginLog;
    private readonly IChatGui _chatGui;

    private bool _warnedAboutTruncation;
    private string? _reportedTemplateError;
    private object? _activityTrack;
    private ScriptObject? _activity;

    public TitleRenderingService(TemplateCache templateCache, IPluginLog pluginLog, IChatGui chatGui)
    {
        _templateCache = templateCache;
        _pluginLog = pluginLog;
        _chatGui = chatGui;
    }

    public static void WarmUp(ActivityConfig activityConfig, IPluginLog pluginLog, IChatGui chatGui)
    {
        try
        {
            var service = new TitleRenderingService(new TemplateCache(pluginLog), pluginLog, chatGui);
            var track = new FullTrack
            {
                Name = "Warm up",
                Artists = [new SimpleArtist { Name = "Warm up" }],
                Album = new SimpleAlbum { Name = "Warm up" },
                DurationMs = 1,
            };
            var title = service._templateCache.GetOrCreate(activityConfig.TitleTemplate, out _)
                ?.Render(new { Activity = CreateActivity(track, new UpdaterContext()), Context = new UpdaterContext() }, member => member.Name);
            service.SerializeTitleData(title ?? string.Empty, activityConfig, isHonorificSupporter: false);
            HonorificTitleReader.TryExtractCustomTitle("{\"Title\":\"Warm up\"}", out _);
        }
        catch (Exception e)
        {
            pluginLog.Debug(e, "Title warm-up failed");
        }
    }

    public string? RenderTitle(ActivityConfig activityConfig, FullTrack track, UpdaterContext context)
    {
        var template = _templateCache.GetOrCreate(activityConfig.TitleTemplate, out var errorMessage);

        if (template == null)
        {
            ReportTemplateErrorOnce(errorMessage);
            return null;
        }
        _reportedTemplateError = null;

        var title = template.Render(new { Activity = GetActivity(track, context), Context = context }, member => member.Name);

        if (title.Length > MAX_TITLE_LENGTH)
        {
            title = TruncateToLimit(title);
            WarnAboutTruncationOnce();
        }

        return title;
    }

    public bool PassesFilter(ActivityConfig activityConfig, object track)
    {
        if (string.IsNullOrWhiteSpace(activityConfig.FilterTemplate)) return true;
        return PassesFilter(_templateCache.GetOrCreate(activityConfig.FilterTemplate, out _), track);
    }

    internal static bool PassesFilter(Template? filter, object track)
    {
        if (filter == null || filter.HasErrors) return true;

        try
        {
            var result = filter.Render(new { Activity = track }, member => member.Name).Trim();
            return !bool.TryParse(result, out var passes) || passes;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private void ReportTemplateErrorOnce(string? errorMessage)
    {
        if (errorMessage == _reportedTemplateError) return;
        _reportedTemplateError = errorMessage;
        _chatGui.PrintError($"SpotifyHonorific: {errorMessage}");
    }

    private ScriptObject GetActivity(object track, UpdaterContext context)
    {
        if (!ReferenceEquals(track, _activityTrack) || _activity == null)
        {
            _activity = CreateActivity(track, context);
            _activityTrack = track;
        }

        var activity = (ScriptObject)_activity.Clone(false);
        SetProgress(activity, context);
        return activity;
    }

    // The track's own members plus ProgressMs, kept within the track's length
    // (it would otherwise run past the end while polls are failing).
    internal static ScriptObject CreateActivity(object track, UpdaterContext context)
    {
        var activity = new ScriptObject();
        activity.Import(track, renamer: member => member.Name);
        SetProgress(activity, context);
        return activity;
    }

    private static void SetProgress(ScriptObject activity, UpdaterContext context)
    {
        var progressMs = (DateTimeOffset.UtcNow - context.TrackStartedAt)?.TotalMilliseconds ?? 0;
        activity["ProgressMs"] = (int)Math.Clamp(progressMs, 0, (int)activity["DurationMs"]!);
    }

    // Honorific rejects titles over the limit outright. Dropping the render
    // used to leave the previous song's title on screen with no visible
    // update, which read as the plugin being broken. Cutting the tail keeps
    // the title moving; the one-time notice tells the user how to control
    // where the cut lands.
    private static string TruncateToLimit(string title) => title[..MAX_TITLE_LENGTH].TrimEnd();

    private void WarnAboutTruncationOnce()
    {
        if (_warnedAboutTruncation) return;
        _warnedAboutTruncation = true;

        var message = $"A rendered title exceeded {MAX_TITLE_LENGTH} characters and was cut short. Use 'string.truncate' in your template to choose where it is trimmed.";
        _pluginLog.Warning(message);
        _chatGui.Print(message, "SpotifyHonorific");
    }

    public string SerializeTitleData(string title, ActivityConfig activityConfig, bool isHonorificSupporter)
    {
        var data = new Dictionary<string, object?>(6)
        {
            { "Title", title },
            { "IsPrefix", activityConfig.IsPrefix },
            { "Color", activityConfig.Color },
        };

        var hasGradient = isHonorificSupporter && activityConfig.GradientColourSet != null;
        if (hasGradient)
        {
            data["GradientColourSet"] = activityConfig.GradientColourSet;
            data["GradientAnimationStyle"] = (int?)activityConfig.GradientAnimationStyle;
            if (activityConfig.GradientColourSet == -1)
            {
                data["Glow"] = activityConfig.Glow;
                data["Color3"] = activityConfig.Color3;
            }
        }
        else
        {
            data["Glow"] = activityConfig.Glow;
        }

        return JsonConvert.SerializeObject(data, Formatting.None);
    }
}
