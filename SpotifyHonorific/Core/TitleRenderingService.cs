using Dalamud.Plugin.Services;
using Newtonsoft.Json;
using SpotifyAPI.Web;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Updaters;
using System.Collections.Generic;

namespace SpotifyHonorific.Core;

public class TitleRenderingService
{
    internal const ushort MAX_TITLE_LENGTH = 32;

    private readonly TemplateCache _templateCache;
    private readonly IPluginLog _pluginLog;
    private readonly IChatGui _chatGui;

    private bool _warnedAboutTruncation;

    public TitleRenderingService(TemplateCache templateCache, IPluginLog pluginLog, IChatGui chatGui)
    {
        _templateCache = templateCache;
        _pluginLog = pluginLog;
        _chatGui = chatGui;
    }

    public string? RenderTitle(ActivityConfig activityConfig, FullTrack track, UpdaterContext context)
    {
        var template = _templateCache.GetOrCreate(activityConfig.TitleTemplate, out var errorMessage);

        if (template == null)
        {
            _chatGui.PrintError($"SpotifyHonorific: {errorMessage}");
            return null;
        }

        var title = template.Render(new { Activity = CreateActivity(track, context), Context = context }, member => member.Name);

        if (title.Length > MAX_TITLE_LENGTH)
        {
            title = TruncateToLimit(title);
            WarnAboutTruncationOnce();
        }

        return title;
    }

    // The track's own members plus ProgressMs, kept within the track's length
    // (it would otherwise run past the end while polls are failing).
    internal static Scriban.Runtime.ScriptObject CreateActivity(object track, UpdaterContext context)
    {
        var activity = new Scriban.Runtime.ScriptObject();
        Scriban.Runtime.ScriptObjectExtensions.Import(activity, track, renamer: member => member.Name);
        var progressMs = (System.DateTimeOffset.UtcNow - context.TrackStartedAt)?.TotalMilliseconds ?? 0;
        activity["ProgressMs"] = (int)System.Math.Clamp(progressMs, 0, (int)activity["DurationMs"]!);
        return activity;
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
