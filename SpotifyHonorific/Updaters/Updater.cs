using Dalamud.Game.ClientState.Conditions;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;
using SpotifyAPI.Web;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Utils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;

namespace SpotifyHonorific.Updaters;

public partial class Updater : IDisposable
{
    private const double POLLING_INTERVAL_SECONDS = 2.0;
    internal const double PROTECTED_EDGE_POLL_SECONDS = 5.0;
    internal const double PROTECTED_MID_POLL_SECONDS = 10.0;
    internal const double PROTECTED_IDLE_POLL_SECONDS = 15.0;
    internal const double IDLE_AFTER_SILENT_SECONDS = 60.0;
    internal const int TRACK_START_WINDOW_MS = 30_000;
    internal const int TRACK_END_WINDOW_MS = 20_000;
    private const double AUTH_NOTIFICATION_COOLDOWN_SECONDS = 600.0;
    private const uint AFK_ONLINE_STATUS_ID = 17;
    private const double AFK_MUSIC_GRACE_SECONDS = 10.0;
    internal const double AFK_IDLE_POLL_SECONDS = 30.0;
    internal const double LOCAL_MEDIA_POLL_SECONDS = 1.0;
    internal const double LOCAL_MEDIA_IDLE_POLL_SECONDS = 3.0;
    internal const double TEXT_RENDER_INTERVAL_SECONDS = 0.5;
    internal const double POLL_FAILURE_GRACE_SECONDS = 60.0;
    // Players report stopped for about a second between songs, seen in traces of the Spotify app.
    internal const double LOCAL_STOP_GRACE_SECONDS = 3.0;
    private const double HONORIFIC_RETRY_SECONDS = 30.0;
    private const double TRACE_PROBE_SECONDS = 1.0;

    private static readonly ConditionFlag[] DutyFlags = [ConditionFlag.BoundByDuty, ConditionFlag.BoundByDuty56, ConditionFlag.BoundByDuty95];
    private static readonly ConditionFlag[] LoadingFlags = [ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51];

    private readonly IChatGui _chatGui;
    private readonly Config _config;
    private readonly IFramework _framework;
    private readonly IPluginLog _pluginLog;
    private readonly INotificationManager _notificationManager;
    private readonly ICondition _condition;
    private readonly ICallGateSubscriber<int, string, object> _setCharacterTitleSubscriber;
    private readonly ICallGateSubscriber<int, object> _clearCharacterTitleSubscriber;

    private readonly SpotifyPollingService _pollingService;
    private readonly Lazy<LocalMediaSource> _localMedia = new(LocalMediaSource.ForThisComputer);
    private readonly TitleRenderingService _renderingService;

    public bool IsPlayerAfk { get; private set; }
    public bool IsPausedForDuty { get; private set; }

    public bool HonorificMissing { get; private set; }

    private readonly PlaybackState _playbackState;
    private readonly UpdaterContext _updaterContext = new();
    private readonly Stopwatch _titleClock = new();
    private readonly IClientState _clientState;
    private readonly IObjectTable _objectTable;
    private readonly NearbyTitleWatcher _nearbyTitleWatcher;

    private double _pollingTimer;
    private double _currentPollIntervalSeconds = POLLING_INTERVAL_SECONDS;

    private bool _isActive;
    private bool _isLoggedIn;
    private volatile bool _disposed;
    private bool _isPolling;
    private bool _isMusicPlaying;
    private string? _currentTrackId;
    private Action? _updateAction;
    private bool _titleSent;
    private bool _trackRendered;
    private string? _lastSentTitle;
    private bool _titleShown;
    private bool _clearDeferred;
    private bool _hasLoggedAfk;
    private double _authNotificationTimer;
    private double _musicOffSeconds;
    private double _renderTimer;
    private bool _isTitleTimeDependent;
    private int _lastSeenConfigRevision;
    private DateTime? _pollFailureStreakStart;
    private DateTime? _stoppedSince;
    private DateTime _honorificRetryAt;
    private double _traceProbeTimer;
    private string _traceHonorificView = string.Empty;
    private string _traceHeldTitle = string.Empty;

    private readonly HashSet<string> _tracksPlayedThisSession = new(100);
    private readonly DateTime _sessionStartTime;

    public Updater(IChatGui chatGui, Config config, IFramework framework, IDalamudPluginInterface pluginInterface, IPluginLog pluginLog, IClientState clientState, IObjectTable objectTable, ICondition condition, PlaybackState playbackState, INotificationManager notificationManager, NearbyTitleWatcher nearbyTitleWatcher, SpotifyPollingService spotifyPollingService)
    {
        _chatGui = chatGui;
        _config = config;
        _framework = framework;
        _pluginLog = pluginLog;
        _clientState = clientState;
        _objectTable = objectTable;
        _condition = condition;
        _playbackState = playbackState;
        _notificationManager = notificationManager;
        _nearbyTitleWatcher = nearbyTitleWatcher;

        _setCharacterTitleSubscriber = pluginInterface.GetIpcSubscriber<int, string, object>("Honorific.SetCharacterTitle");
        _clearCharacterTitleSubscriber = pluginInterface.GetIpcSubscriber<int, object>("Honorific.ClearCharacterTitle");

        _pollingService = spotifyPollingService;
        _renderingService = new TitleRenderingService(pluginLog, chatGui);

        var warmUpConfig = config.ActiveConfig()?.Clone();
        if (warmUpConfig != null)
        {
            _ = Task.Run(() => TitleRenderingService.WarmUp(warmUpConfig, pluginLog, chatGui));
        }

        _clientState.Login += OnLogin;
        _clientState.Logout += OnLogout;
        _condition.ConditionChange += OnConditionChange;
        _sessionStartTime = DateTime.Now;
        _lastSeenConfigRevision = config.Revision;

        _framework.RunOnFrameworkThread(() =>
        {
            _isLoggedIn = _clientState.IsLoggedIn;
            RefreshActivity();
        });
    }

    public void Dispose()
    {
        _disposed = true;
        _condition.ConditionChange -= OnConditionChange;
        _clientState.Logout -= OnLogout;
        _clientState.Login -= OnLogin;
        _framework.Update -= OnFrameworkUpdate;
        if (_localMedia.IsValueCreated) _localMedia.Value.Dispose();
        if (_titleShown) _framework.RunOnFrameworkThread(ClearHonorificTitle);
        GC.SuppressFinalize(this);
    }

    public void RequestActivityRefresh() => _framework.RunOnFrameworkThread(RefreshActivity);

    private void RefreshActivity()
    {
        if (_disposed) return;

        IsPausedForDuty = _config.PauseInDuties && IsInDuty();
        var active = _config.Enabled && _isLoggedIn && !IsPausedForDuty;

        if (Diagnostics.Enabled)
        {
            Diagnostics.Event(
                $"activity: enabled={_config.Enabled} loggedIn={_isLoggedIn} pauseInDuties={_config.PauseInDuties} " +
                $"boundByDuty={_condition[ConditionFlag.BoundByDuty]} boundByDuty56={_condition[ConditionFlag.BoundByDuty56]} " +
                $"boundByDuty95={_condition[ConditionFlag.BoundByDuty95]} active={active} wasActive={_isActive}");
        }

        // Nearby samples only feed right-click queueing, which needs a Spotify login.
        _nearbyTitleWatcher.SetTitleActive(active && _pollingService.HasLogin);
        if (active == _isActive) return;
        _isActive = active;

        if (active)
        {
            _pollingTimer = _currentPollIntervalSeconds;
            _framework.Update += OnFrameworkUpdate;
            return;
        }

        _framework.Update -= OnFrameworkUpdate;
        _isMusicPlaying = false;
        _authNotificationTimer = 0;
        _pollFailureStreakStart = null;
        ClearTitle("plugin inactive");
    }

    private bool IsInDuty() => _condition.Any(DutyFlags);

    private void OnLogin()
    {
        _isLoggedIn = true;
        RefreshActivity();
    }

    private void OnLogout(int type, int code)
    {
        _isLoggedIn = false;
        RefreshActivity();
    }

    private void OnConditionChange(ConditionFlag flag, bool value)
    {
        if (Array.IndexOf(DutyFlags, flag) >= 0) RefreshActivity();
        else if (!value && Array.IndexOf(LoadingFlags, flag) >= 0) OnLoadFinished(flag);
    }

    // Honorific drops IPC titles of characters missing from the object table, as ours is during every load screen.
    private void OnLoadFinished(ConditionFlag flag)
    {
        if (Diagnostics.Enabled)
        {
            Diagnostics.Event(
                $"load finished: flag={flag} titleShown={_titleShown} pending={_updateAction != null} " +
                $"localPlayer={_objectTable.LocalPlayer != null} lastTitle='{_lastSentTitle}'");
        }
        if (_clearDeferred)
        {
            Diagnostics.Event("load finished, retrying deferred title clear");
            ClearHonorificTitle();
            return;
        }
        _titleSent = false;
        _renderTimer = TEXT_RENDER_INTERVAL_SECONDS; // pre-charge so the re-send lands on the next frame
    }

    internal void CheckConfigRevision()
    {
        if (_config.Revision == _lastSeenConfigRevision) return;
        _lastSeenConfigRevision = _config.Revision;

        Diagnostics.Event($"config revision {_config.Revision}, title will be rebuilt on the next poll");
        ForgetTitle();
        if (_config.UsesLocalMedia) _currentPollIntervalSeconds = Math.Min(_currentPollIntervalSeconds, LOCAL_MEDIA_POLL_SECONDS);
    }

    private void OnFrameworkUpdate(IFramework framework)
    {
        var deltaSeconds = framework.UpdateDelta.TotalSeconds;
        UpdateMusicOffTimer(deltaSeconds);

        if (!HandleAfkStatus(deltaSeconds))
        {
            CheckConfigRevision();
            ProcessTitleUpdate(deltaSeconds);
            HandlePolling(deltaSeconds);
        }

        if (Diagnostics.Enabled) TraceHonorificView(deltaSeconds);
    }

    // Asks Honorific what it actually shows on the local player, so a title dropped on Honorific's side shows up in the trace.
    private void TraceHonorificView(double deltaSeconds)
    {
        _traceProbeTimer += deltaSeconds;
        if (_traceProbeTimer < TRACE_PROBE_SECONDS) return;
        _traceProbeTimer = 0;

        var shows = _nearbyTitleWatcher.TitleReader.TryGetTitle(0, DateTime.UtcNow, out var title) ? title : null;
        var expected = _titleShown ? _lastSentTitle : null;
        var localPlayer = _objectTable.LocalPlayer != null;
        var view = shows == expected
            ? $"honorific view: matches ({(expected == null ? "no title" : "our title")}) localPlayer={localPlayer}"
            : $"honorific view: MISMATCH shows='{shows ?? "(none)"}' expected='{expected ?? "(none)"}' localPlayer={localPlayer} lastSent={_titleSent}";
        Diagnostics.Changed(ref _traceHonorificView, view);
    }

    private void UpdateMusicOffTimer(double deltaSeconds)
    {
        _musicOffSeconds = _isMusicPlaying ? 0.0 : _musicOffSeconds + deltaSeconds;
    }

    private bool HandleAfkStatus(double deltaSeconds)
    {
        var wasAfk = IsPlayerAfk;
        IsPlayerAfk = IsLocalPlayerAfk();

        if (ShouldPauseForAfk())
        {
            EngageAfkPause(deltaSeconds);
            return true;
        }

        // Honorific may drop our title while the character is flagged AFK.
        if (ShouldResendOnAfkExit(wasAfk, IsPlayerAfk))
        {
            Diagnostics.Event("afk ended, resending title");
            _titleSent = false;
            _renderTimer = TEXT_RENDER_INTERVAL_SECONDS;
        }

        _hasLoggedAfk = false;
        return false;
    }

    internal static bool ShouldResendOnAfkExit(bool wasAfk, bool isAfkNow) => wasAfk && !isAfkNow;

    private bool IsLocalPlayerAfk()
        => _objectTable.LocalPlayer?.OnlineStatus.RowId == AFK_ONLINE_STATUS_ID;

    private bool ShouldPauseForAfk()
        => ShouldPauseForAfk(_config.UsesLocalMedia, IsPlayerAfk, _isMusicPlaying, _musicOffSeconds);

    // Local modes make no Spotify requests, and the Linux helper stops between slow AFK polls.
    internal static bool ShouldPauseForAfk(bool usesLocalMedia, bool isAfk, bool isMusicPlaying, double musicOffSeconds)
        => !usesLocalMedia && isAfk && !isMusicPlaying && musicOffSeconds > AFK_MUSIC_GRACE_SECONDS;

    private void EngageAfkPause(double deltaSeconds)
    {
        if (!_hasLoggedAfk)
        {
            _pluginLog.Debug("Player is AFK and no music is playing, backing off to a slow heartbeat.");
            _hasLoggedAfk = true;
        }
        _pollFailureStreakStart = null;
        ClearTitle("afk with no music");
        HeartbeatPoll(deltaSeconds);
    }

    private void HeartbeatPoll(double deltaSeconds)
    {
        if (NeedsSpotifyLogin) return;

        _pollingTimer += deltaSeconds;
        if (_pollingTimer < AFK_IDLE_POLL_SECONDS || _isPolling) return;

        _pollingTimer = 0.0;
        StartPoll();
    }

    internal void ProcessTitleUpdate(double deltaSeconds)
    {
        if (_updateAction == null) return;

        // Summed UpdateDelta ran about 10% slow in traces, so the template clock reads a real timer.
        _updaterContext.SecsElapsed = _titleClock.Elapsed.TotalSeconds;

        if (!_isTitleTimeDependent && _titleSent && _trackRendered) return;
        if (!TimerElapsed(ref _renderTimer, deltaSeconds, TEXT_RENDER_INTERVAL_SECONDS)) return;
        if (HonorificMissing && DateTime.UtcNow < _honorificRetryAt) return;

        try
        {
            _updateAction();
            HonorificMissing = false;
        }
        catch (IpcNotReadyError)
        {
            _honorificRetryAt = DateTime.UtcNow.AddSeconds(HONORIFIC_RETRY_SECONDS);
            if (HonorificMissing) return;
            HonorificMissing = true;
            Diagnostics.Event("honorific ipc not ready, title not sent");
            _chatGui.PrintError("SpotifyHonorific: Honorific is not installed or not enabled, so your title cannot be shown. Install Honorific from the Dalamud plugin installer.");
        }
        catch (Exception e)
        {
            Diagnostics.Error(e, "title update");
            _chatGui.PrintError($"SpotifyHonorific: Failed to update title. Check /xllog for details.");
            ForgetTitle();
        }
    }

    private void HandlePolling(double deltaSeconds)
    {
        _pollingTimer += deltaSeconds;

        if (NeedsSpotifyLogin)
        {
            _nearbyTitleWatcher.SetTitleActive(false);
            ClearTitle("not authenticated");
            ShowAuthNotificationIfDue(deltaSeconds);
            return;
        }

        _authNotificationTimer = 0;

        if (_pollingTimer < _currentPollIntervalSeconds || _isPolling)
        {
            return;
        }

        if (_config.EnableDebugLogging)
        {
            _pluginLog.Debug($"POLLING NOW. Timer: {_pollingTimer:F2}/{_currentPollIntervalSeconds:F0}s | IsPlaying: {_isMusicPlaying}");
        }

        _pollingTimer = 0.0;
        StartPoll();
    }

    public string? LocalMediaUnavailableReason => _localMedia.Value.UnavailableReason;

    private bool NeedsSpotifyLogin => !_config.UsesLocalMedia && !_pollingService.HasLogin;

    private void StartPoll()
    {
        _nearbyTitleWatcher.SetTitleActive(_pollingService.HasLogin);
        _isPolling = true;
        _ = Task.Run(PollSpotifyAsync);
    }

    private async Task PollSpotifyAsync()
    {
        try
        {
            var result = _config.UsesLocalMedia
                ? await _localMedia.Value.GetCurrentlyPlayingTrackAsync(_config.SongSource == SongSource.LocalAnyPlayer, _config.AnyPlayerMusicOnly).ConfigureAwait(false)
                : await _pollingService.GetCurrentlyPlayingTrackAsync().ConfigureAwait(false);
            if (_disposed) return;
            await _framework.RunOnFrameworkThread(() => ProcessPollResult(result, DateTime.UtcNow)).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _pluginLog.Warning(e, "Spotify poll failed");
        }
        finally
        {
            _isPolling = false;
            if (_disposed && _localMedia.IsValueCreated) _localMedia.Value.Dispose();
        }
    }

    internal void ProcessPollResult(SpotifyPollResult? result, DateTime utcNow)
    {
        if (!_isActive || _disposed) return;

        var failureStreakSeconds = StreakSeconds(ref _pollFailureStreakStart, result == null, utcNow);
        var stoppedSeconds = result == null ? 0 : StreakSeconds(ref _stoppedSince, result.Track == null, utcNow);
        var stopGraceSeconds = _config.UsesLocalMedia ? LOCAL_STOP_GRACE_SECONDS : 0;
        var outcome = ClassifyPoll(result, failureStreakSeconds, POLL_FAILURE_GRACE_SECONDS, stoppedSeconds, stopGraceSeconds);

        if (outcome == PollOutcome.HoldTitle)
        {
            _currentPollIntervalSeconds = NextPollInterval(_isMusicPlaying, null, null, _musicOffSeconds);
            return;
        }

        var track = result?.Track;
        _playbackState.CurrentTrack = track;

        var silentSeconds = result == null ? failureStreakSeconds : _musicOffSeconds;
        _currentPollIntervalSeconds = NextPollInterval(track != null, result?.ProgressMs, track?.DurationMs, silentSeconds);

        if (outcome == PollOutcome.Playing && track != null)
        {
            _updaterContext.TrackStartedAt = _playbackState.TrackStartedAt = DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(result!.ProgressMs ?? 0);
            _isMusicPlaying = true;
            _tracksPlayedThisSession.Add(TrackKey(track));
            ProcessCurrentlyPlayingTrack(track);
        }
        else
        {
            _isMusicPlaying = false;
            ClearTitle(result == null ? "spotify unreachable past the grace period" : "spotify reports nothing playing");
        }
    }

    internal static double StreakSeconds(ref DateTime? since, bool inStreak, DateTime now)
    {
        if (!inStreak)
        {
            since = null;
            return 0;
        }

        since ??= now;
        return (now - since.Value).TotalSeconds;
    }

    internal static PollOutcome ClassifyPoll(
        SpotifyPollResult? result, double failureStreakSeconds, double graceSeconds, double stoppedSeconds = 0, double stopGraceSeconds = 0)
    {
        if (result != null)
        {
            if (result.Track != null) return PollOutcome.Playing;
            return stoppedSeconds < stopGraceSeconds ? PollOutcome.HoldTitle : PollOutcome.Stopped;
        }

        return failureStreakSeconds < graceSeconds ? PollOutcome.HoldTitle : PollOutcome.Stopped;
    }

    private double NextPollInterval(bool hasTrack, int? progressMs, int? durationMs, double silentSeconds)
        => _config.UsesLocalMedia
            ? silentSeconds >= IDLE_AFTER_SILENT_SECONDS ? LOCAL_MEDIA_IDLE_POLL_SECONDS : LOCAL_MEDIA_POLL_SECONDS
            : ComputeNextPollInterval(_config.RateLimitProtection, hasTrack, progressMs, durationMs, silentSeconds);

    internal static double ComputeNextPollInterval(bool protectionOn, bool hasTrack, int? progressMs, int? durationMs, double silentSeconds)
    {
        if (!hasTrack)
        {
            return protectionOn || silentSeconds >= IDLE_AFTER_SILENT_SECONDS
                ? PROTECTED_IDLE_POLL_SECONDS
                : POLLING_INTERVAL_SECONDS;
        }

        if (!protectionOn) return POLLING_INTERVAL_SECONDS;
        if (progressMs == null || durationMs is null or <= 0) return PROTECTED_EDGE_POLL_SECONDS;
        if (progressMs < TRACK_START_WINDOW_MS) return PROTECTED_EDGE_POLL_SECONDS;
        if (durationMs - progressMs <= TRACK_END_WINDOW_MS) return PROTECTED_EDGE_POLL_SECONDS;
        return PROTECTED_MID_POLL_SECONDS;
    }

    // Spotify gives local files no id, only a uri built from their tags and length.
    internal static string TrackKey(FullTrack track) => track.Id ?? track.Uri;

    private void ProcessCurrentlyPlayingTrack(FullTrack track)
    {
        var trackKey = TrackKey(track);
        if (_updateAction != null && trackKey == _currentTrackId) return;
        _currentTrackId = trackKey;

        var activityConfig = _config.WithLock(() =>
            _config.ActiveConfig());

        if (Diagnostics.Enabled)
        {
            Diagnostics.Event($"track: '{track.Name}' id={track.Id} config={activityConfig?.Name ?? "(none)"}");
        }

        if (activityConfig == null)
        {
            ClearTitle("no active config");
            return;
        }

        _updaterContext.SecsElapsed = 0;
        _titleClock.Restart();
        _isTitleTimeDependent = TemplateHelper.IsTimeDependent(activityConfig);
        _renderTimer = TEXT_RENDER_INTERVAL_SECONDS; // pre-charge: first render lands on the next frame
        _trackRendered = false;
        _updateAction = () => RenderAndSetTitle(activityConfig, track);
    }

    private void RenderAndSetTitle(ActivityConfig activityConfig, FullTrack track)
    {
        // Honorific silently ignores a title for a character that is not loaded yet.
        if (_objectTable.LocalPlayer == null)
        {
            Diagnostics.Changed(ref _traceHeldTitle, "title held: local player not loaded");
            return;
        }
        _traceHeldTitle = string.Empty;

        var title = _renderingService.RenderTitle(activityConfig, track, _updaterContext);
        if (title == null) return;
        _trackRendered = true;

        if (title == _lastSentTitle && _titleSent) return;

        var serializedData = _renderingService.SerializeTitleData(title, activityConfig, _config.IsHonorificSupporter);
        if (_config.EnableDebugLogging)
        {
            _pluginLog.Debug($"Call Honorific SetCharacterTitle IPC with:\n{serializedData}");
        }

        _setCharacterTitleSubscriber.InvokeAction(0, serializedData);
        _titleSent = true;
        _lastSentTitle = title;
        _titleShown = true;
        _clearDeferred = false;
        if (Diagnostics.Enabled)
        {
            Diagnostics.Event($"title sent: '{title}' localPlayer={_objectTable.LocalPlayer != null}");
        }
    }

    internal static bool TimerElapsed(ref double timer, double deltaSeconds, double interval)
    {
        timer += deltaSeconds;
        if (timer < interval) return false;

        timer = 0;
        return true;
    }

    private void ShowAuthNotificationIfDue(double deltaSeconds)
    {
        if (!_config.EnableNotifications || !TimerElapsed(ref _authNotificationTimer, deltaSeconds, AUTH_NOTIFICATION_COOLDOWN_SECONDS)) return;

        _notificationManager.AddNotification(new Notification
        {
            Title = "SpotifyHonorific",
            Content = "Spotify authentication required. Use /spotifyhonorific config to set up.",
            Type = NotificationType.Warning,
            Minimized = false,
        });
    }

    private void ForgetTitle()
    {
        _updateAction = null;
        _titleSent = false;
    }

    private void ClearTitle(string reason)
    {
        _updateAction = null;
        if (!_titleShown) return;
        if (_clearDeferred)
        {
            if (_objectTable.LocalPlayer != null) ClearHonorificTitle();
            return;
        }

        Diagnostics.Event($"title cleared: {reason}");
        _pluginLog.Debug("Call Honorific ClearCharacterTitle IPC");
        _framework.RunOnFrameworkThread(ClearHonorificTitle);
        ForgetTitle();
    }

    private void ClearHonorificTitle()
    {
        // Honorific ignores a clear for a character missing from the object table, so keep it owed until the load ends.
        if (_objectTable.LocalPlayer == null)
        {
            _clearDeferred = true;
            Diagnostics.Event("title clear deferred: local player not loaded");
            return;
        }
        _clearDeferred = false;
        _titleShown = false;
        try
        {
            _clearCharacterTitleSubscriber.InvokeAction(0);
        }
        catch (IpcNotReadyError)
        {
            Diagnostics.Event("honorific ipc not ready, title not cleared");
        }
    }
}
