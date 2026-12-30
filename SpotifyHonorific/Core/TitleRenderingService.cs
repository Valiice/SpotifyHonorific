using Dalamud.Plugin.Services;
using Newtonsoft.Json;
using Scriban;
using Scriban.Runtime;
using Scriban.Syntax;
using SpotifyAPI.Web;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Updaters;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;

namespace SpotifyHonorific.Core;

public class TitleRenderingService
{
    internal const ushort MAX_TITLE_LENGTH = 32;
    private const int MAX_TEMPLATE_STRING_LENGTH = 1024;
    // Templates are shared between users, and Scriban's default 10 s regex timeout would freeze the game thread.
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan RenderDeadline = TimeSpan.FromMilliseconds(250);

    private readonly IPluginLog _pluginLog;
    private readonly IChatGui _chatGui;

    private bool _warnedAboutTruncation;
    private string? _reportedTemplateError;
    private object? _activityTrack;
    private ScriptObject? _activity;
    private string? _templateSource;
    private Template? _template;
    private (string TrackKey, string Template)? _slowFailure;
    private readonly ScriptObject _globals = new();
    private TemplateContext? _templateContext;

    public TitleRenderingService(IPluginLog pluginLog, IChatGui chatGui)
    {
        _pluginLog = pluginLog;
        _chatGui = chatGui;
    }

    public static void WarmUp(ActivityConfig activityConfig, IPluginLog pluginLog, IChatGui chatGui)
    {
        try
        {
            var service = new TitleRenderingService(pluginLog, chatGui);
            var track = new FullTrack
            {
                Name = "Warm up",
                Artists = [new SimpleArtist { Name = "Warm up" }],
                Album = new SimpleAlbum { Name = "Warm up" },
                DurationMs = 1,
            };
            var template = service.GetTemplate(activityConfig.TitleTemplate, out _);
            var title = template == null ? null : Render(template, CreateActivity(track, new UpdaterContext()), new UpdaterContext());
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
        var request = (Updater.TrackKey(track), activityConfig.TitleTemplate);
        if (request == _slowFailure) return null;
        _slowFailure = null;

        var template = GetTemplate(activityConfig.TitleTemplate, out var errorMessage);
        if (template == null)
        {
            ReportTemplateErrorOnce(errorMessage);
            return null;
        }

        string title;
        var startedAt = Stopwatch.GetTimestamp();
        try
        {
            title = RenderWithSharedContext(template, GetActivity(track, context), context);
        }
        catch (ScriptRuntimeException e)
        {
            if (IsSlowFailure(e, Stopwatch.GetElapsedTime(startedAt))) _slowFailure = request;
            ReportTemplateErrorOnce($"Template error: {e.Message}");
            return null;
        }
        _reportedTemplateError = null;

        if (title.Length > MAX_TITLE_LENGTH)
        {
            title = TruncateToLimit(title);
            WarnAboutTruncationOnce();
        }

        return title;
    }

    internal static bool IsSlowFailure(Exception error, TimeSpan elapsed)
        => elapsed >= RenderDeadline || error is ScriptAbortException || error.InnerException is RegexMatchTimeoutException;

    private Template? GetTemplate(string source, out string? errorMessage)
    {
        if (_template == null || source != _templateSource)
        {
            _templateSource = source;
            _template = Template.Parse(source);
            if (_template.HasErrors) _pluginLog.Error(DescribeErrors(_template));
        }

        errorMessage = _template.HasErrors ? DescribeErrors(_template) : null;
        return _template.HasErrors ? null : _template;
    }

    private static string DescribeErrors(Template template)
        => $"Template parsing failed: {string.Join(", ", template.Messages)}";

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

    internal static string Render(Template template, ScriptObject activity, UpdaterContext context)
    {
        var templateContext = CreateContext();
        templateContext.PushGlobal(new ScriptObject { ["Activity"] = activity, ["Context"] = context });
        return RenderBeforeDeadline(template, templateContext);
    }

    private string RenderWithSharedContext(Template template, ScriptObject activity, UpdaterContext context)
    {
        if (_templateContext == null)
        {
            _templateContext = CreateContext();
            _templateContext.PushGlobal(_globals);
        }

        _globals["Activity"] = activity;
        _globals["Context"] = context;
        // Assignments land in this scope, so no template variable carries over to the next render.
        _templateContext.PushGlobal(new ScriptObject());
        try
        {
            return RenderBeforeDeadline(template, _templateContext);
        }
        catch
        {
            // A failed render leaves its partial output in the context.
            _templateContext = null;
            throw;
        }
        finally
        {
            _templateContext?.PopGlobal();
        }
    }

    // Relaxed target access turns Activity.Artists[0].Name into an empty value when a song has no artist, instead of an error.
    private static TemplateContext CreateContext() => new()
    {
        MemberRenamer = member => member.Name,
        EnableRelaxedTargetAccess = true,
        RegexTimeOut = RegexTimeout,
        LimitToString = MAX_TEMPLATE_STRING_LENGTH,
    };

    private static string RenderBeforeDeadline(Template template, TemplateContext templateContext)
    {
        using var deadline = new CancellationTokenSource(RenderDeadline);
        templateContext.CancellationToken = deadline.Token;
        return template.Render(templateContext);
    }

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

    // Honorific rejects titles over the limit outright; the cut must not split an emoji's surrogate pair.
    private static string TruncateToLimit(string title)
    {
        var end = char.IsHighSurrogate(title[MAX_TITLE_LENGTH - 1]) ? MAX_TITLE_LENGTH - 1 : MAX_TITLE_LENGTH;
        return title[..end].TrimEnd();
    }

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
            if (activityConfig.GradientColourSet == ActivityConfig.TwoColourSet)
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
