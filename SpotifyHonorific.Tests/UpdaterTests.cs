using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FluentAssertions;
using NSubstitute;
using SpotifyAPI.Web;
using SpotifyAPI.Web.Http;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Updaters;
using System.Net;
using System.Text.Json;

namespace SpotifyHonorific.Tests;

public class TitleUpdateStateTests
{
    [Fact]
    public void ForceResend_NullsLastSentJson_WithoutClearingUpdateAction()
    {
        var state = new TitleUpdateState
        {
            UpdateAction = () => { },
            LastSentJson = "existing json"
        };
        state.ForceResend();
        state.LastSentJson.Should().BeNull();
        state.UpdateAction.Should().NotBeNull();
    }

    [Fact]
    public void Clear_NullsUpdateAction()
    {
        var state = new TitleUpdateState { UpdateAction = () => { } };
        state.Clear();
        state.UpdateAction.Should().BeNull();
    }

    [Fact]
    public void Clear_NullsLastSentJson()
    {
        var state = new TitleUpdateState { LastSentJson = "existing json" };
        state.Clear();
        state.LastSentJson.Should().BeNull();
    }

    [Fact]
    public void ShouldSend_WhenLastSentJsonIsNull_ReturnsTrue()
    {
        var state = new TitleUpdateState { LastSentJson = null };
        state.ShouldSend("any json").Should().BeTrue();
    }

    [Fact]
    public void ShouldSend_WhenJsonUnchanged_ReturnsFalse()
    {
        var state = new TitleUpdateState { LastSentJson = "same" };
        state.ShouldSend("same").Should().BeFalse();
    }

    [Fact]
    public void ShouldSend_WhenJsonChanges_ReturnsTrue()
    {
        var state = new TitleUpdateState { LastSentJson = "old" };
        state.ShouldSend("new").Should().BeTrue();
    }
}

public class UpdaterTrackSkipGuardTests
{
    [Fact]
    public void ShouldSkipTrackProcessing_SameTrackWithActiveUpdate_ShouldSkip()
    {
        Updater.ShouldSkipTrackProcessing("track1", "track1", () => { }).Should().BeTrue();
    }

    [Fact]
    public void TrackKey_TellsLocalFilesWithoutIdApart()
    {
        var first = new FullTrack { Uri = "spotify:local:::first_recording:120" };
        var second = new FullTrack { Uri = "spotify:local:::second_recording:95" };

        Updater.TrackKey(first).Should().NotBe(Updater.TrackKey(second));
        Updater.ShouldSkipTrackProcessing(Updater.TrackKey(first), Updater.TrackKey(second), () => { }).Should().BeFalse();
    }

    [Fact]
    public void TrackKey_UsesSpotifyIdWhenPresent()
    {
        Updater.TrackKey(new FullTrack { Id = "4PTG3Z6ehGkBFwjybzWkR8", Uri = "spotify:track:4PTG3Z6ehGkBFwjybzWkR8" }).Should().Be("4PTG3Z6ehGkBFwjybzWkR8");
    }

    [Fact]
    public void ShouldSkipTrackProcessing_SameTrackWithNullUpdate_ShouldNotSkip()
    {
        Updater.ShouldSkipTrackProcessing("track1", "track1", null).Should().BeFalse();
    }

    [Fact]
    public void ShouldSkipTrackProcessing_DifferentTrack_ShouldNotSkip()
    {
        Updater.ShouldSkipTrackProcessing("track1", "track2", () => { }).Should().BeFalse();
    }

    [Fact]
    public void ShouldSkipTrackProcessing_NoCurrentTrack_ShouldNotSkip()
    {
        Updater.ShouldSkipTrackProcessing(null, "track1", null).Should().BeFalse();
    }
}

public class AuthNotificationTests
{
    private const double Cooldown = 600.0;

    [Fact]
    public void CheckAuthNotificationDue_BelowCooldown_ShouldNotNotify()
    {
        var (shouldNotify, newTimer) = Updater.CheckAuthNotificationDue(0, 100, Cooldown, true);
        shouldNotify.Should().BeFalse();
        newTimer.Should().BeApproximately(100, 0.001);
    }

    [Fact]
    public void CheckAuthNotificationDue_ExactlyCooldown_ShouldNotify()
    {
        var (shouldNotify, newTimer) = Updater.CheckAuthNotificationDue(0, Cooldown, Cooldown, true);
        shouldNotify.Should().BeTrue();
        newTimer.Should().Be(0);
    }

    [Fact]
    public void CheckAuthNotificationDue_ExceedsCooldown_ShouldNotify()
    {
        var (shouldNotify, newTimer) = Updater.CheckAuthNotificationDue(590, 20, Cooldown, true);
        shouldNotify.Should().BeTrue();
        newTimer.Should().Be(0);
    }

    [Fact]
    public void CheckAuthNotificationDue_AccumulatesAcrossCalls()
    {
        var timer = 0.0;

        bool shouldNotify;
        (shouldNotify, timer) = Updater.CheckAuthNotificationDue(timer, 300, Cooldown, true);
        shouldNotify.Should().BeFalse();
        timer.Should().BeApproximately(300, 0.001);

        (shouldNotify, timer) = Updater.CheckAuthNotificationDue(timer, 300, Cooldown, true);
        shouldNotify.Should().BeTrue();
        timer.Should().Be(0);

        (shouldNotify, timer) = Updater.CheckAuthNotificationDue(timer, 100, Cooldown, true);
        shouldNotify.Should().BeFalse();
        timer.Should().BeApproximately(100, 0.001);
    }

    [Fact]
    public void CheckAuthNotificationDue_NotificationsDisabled_ShouldNeverNotify()
    {
        var (shouldNotify, newTimer) = Updater.CheckAuthNotificationDue(0, Cooldown + 100, Cooldown, false);
        shouldNotify.Should().BeFalse();
        newTimer.Should().Be(0);
    }

    [Fact]
    public void CheckAuthNotificationDue_NotificationsDisabled_ShouldPreserveTimer()
    {
        var (shouldNotify, newTimer) = Updater.CheckAuthNotificationDue(200, 50, Cooldown, false);
        shouldNotify.Should().BeFalse();
        newTimer.Should().BeApproximately(200, 0.001);
    }
}

public class RenderThrottleTests
{
    private const double Interval = 0.5;

    [Fact]
    public void CheckRenderDue_BelowInterval_ShouldNotRender()
    {
        var (shouldRender, newTimer) = Updater.CheckRenderDue(0, 0.016, Interval, true, true);
        shouldRender.Should().BeFalse();
        newTimer.Should().BeApproximately(0.016, 0.0001);
    }

    [Fact]
    public void CheckRenderDue_AtInterval_ShouldRenderAndResetTimer()
    {
        var (shouldRender, newTimer) = Updater.CheckRenderDue(0, Interval, Interval, true, true);
        shouldRender.Should().BeTrue();
        newTimer.Should().Be(0);
    }

    [Fact]
    public void CheckRenderDue_AccumulatesAcrossFrames()
    {
        var timer = 0.0;
        bool shouldRender;

        (shouldRender, timer) = Updater.CheckRenderDue(timer, 0.3, Interval, true, true);
        shouldRender.Should().BeFalse();

        (shouldRender, timer) = Updater.CheckRenderDue(timer, 0.3, Interval, true, true);
        shouldRender.Should().BeTrue();
        timer.Should().Be(0);
    }

    [Fact]
    public void CheckRenderDue_StaticAlreadySent_ShortCircuitsAndPreservesTimer()
    {
        var (shouldRender, newTimer) = Updater.CheckRenderDue(0.4, 100, Interval, false, true);
        shouldRender.Should().BeFalse();
        newTimer.Should().BeApproximately(0.4, 0.0001);
    }

    [Fact]
    public void CheckRenderDue_StaticNotYetSent_PreChargedTimer_RendersImmediately()
    {
        var (shouldRender, newTimer) = Updater.CheckRenderDue(Interval, 0.016, Interval, false, false);
        shouldRender.Should().BeTrue();
        newTimer.Should().Be(0);
    }

    [Fact]
    public void CheckRenderDue_StaticNotYetSent_UnchargedTimer_Throttles()
    {
        var (shouldRender, newTimer) = Updater.CheckRenderDue(0, 0.016, Interval, false, false);
        shouldRender.Should().BeFalse();
        newTimer.Should().BeApproximately(0.016, 0.0001);
    }

    [Theory]
    [InlineData(false, true, 60_000, 200_000, 2.0)]
    [InlineData(false, false, null, null, 2.0)]
    [InlineData(true, false, null, null, 15.0)]       // nothing playing or paused
    [InlineData(true, true, 5_000, 200_000, 5.0)]     // first 30s of track
    [InlineData(true, true, 0, 200_000, 5.0)]         // boundary: track just started
    [InlineData(true, true, 100_000, 200_000, 10.0)]  // mid-track
    [InlineData(true, true, 30_000, 200_000, 10.0)]   // boundary: exactly 30s in
    [InlineData(true, true, 185_000, 200_000, 5.0)]   // last 20s of track
    [InlineData(true, true, 180_000, 200_000, 5.0)]   // boundary: exactly 20s left
    [InlineData(true, true, null, 200_000, 5.0)]      // missing progress: safe fallback
    [InlineData(true, true, 60_000, null, 5.0)]       // missing duration: safe fallback
    [InlineData(true, true, 60_000, 0, 5.0)]          // zero duration: safe fallback
    public void ComputeNextPollInterval_MatchesSpec(bool protectionOn, bool hasTrack, int? progressMs, int? durationMs, double expected)
    {
        Updater.ComputeNextPollInterval(protectionOn, hasTrack, progressMs, durationMs, silentSeconds: 0).Should().Be(expected);
    }

    [Theory]
    [InlineData(59.0, 2.0)]
    [InlineData(60.0, 15.0)]
    [InlineData(3600.0, 15.0)]
    public void ComputeNextPollInterval_LongSilenceRelaxesWithoutProtection(double silentSeconds, double expected)
    {
        Updater.ComputeNextPollInterval(false, false, null, null, silentSeconds).Should().Be(expected);
    }

    [Fact]
    public void ComputeNextPollInterval_SilenceNeverSlowsAPlayingTrack()
    {
        Updater.ComputeNextPollInterval(false, true, 60_000, 200_000, silentSeconds: 3600).Should().Be(2.0);
    }

    [Theory]
    [InlineData(true, true, false, false, true)]
    [InlineData(false, true, false, false, false)]
    [InlineData(true, false, false, false, false)]
    [InlineData(true, true, true, true, false)]
    [InlineData(true, true, false, true, true)]
    [InlineData(true, true, true, false, true)]
    public void ShouldBeActive_MatchesSpec(bool enabled, bool loggedIn, bool pauseInDuties, bool inDuty, bool expected)
    {
        Updater.ShouldBeActive(enabled, loggedIn, pauseInDuties, inDuty).Should().Be(expected);
    }
}

public class ClassifyPollTests
{
    private const double Grace = Updater.POLL_FAILURE_GRACE_SECONDS;

    private static FullTrack MakeTrack() => new() { Id = "track1", Name = "Song", DurationMs = 200_000 };

    [Fact]
    public void TrackPlaying_IsPlaying()
    {
        var result = new SpotifyPollResult(MakeTrack(), 1000);

        Updater.ClassifyPoll(result, 0, Grace).Should().Be(PollOutcome.Playing);
    }

    [Fact]
    public void SuccessfulPollWithNoTrack_IsStopped()
    {
        var result = new SpotifyPollResult(null, null);

        Updater.ClassifyPoll(result, 0, Grace).Should().Be(PollOutcome.Stopped);
    }

    [Fact]
    public void LocalModeGapBetweenSongs_HoldsTheTitleUntilTheGraceEnds()
    {
        var result = new SpotifyPollResult(null, null);
        const double stopGrace = Updater.LOCAL_STOP_GRACE_SECONDS;

        Updater.ClassifyPoll(result, 0, Grace, stoppedSeconds: 1.1, stopGrace).Should().Be(PollOutcome.HoldTitle);
        Updater.ClassifyPoll(result, 0, Grace, stoppedSeconds: stopGrace, stopGrace).Should().Be(PollOutcome.Stopped);
    }

    [Fact]
    public void FailedPoll_HoldsTheTitle()
    {
        Updater.ClassifyPoll(null, 0, Grace).Should().Be(PollOutcome.HoldTitle);
    }

    [Fact]
    public void FailedPollsWithinGrace_KeepHoldingTheTitle()
    {
        Updater.ClassifyPoll(null, Grace - 0.001, Grace).Should().Be(PollOutcome.HoldTitle);
    }

    [Fact]
    public void FailedPollsPastGrace_GiveUpAndClear()
    {
        Updater.ClassifyPoll(null, Grace, Grace).Should().Be(PollOutcome.Stopped);
    }
}

public class AfkResumeTests
{
    [Fact]
    public void AfkWithoutMusic_PausesOnlyInSpotifyAccountMode()
    {
        Updater.ShouldPauseForAfk(usesLocalMedia: false, isAfk: true, isMusicPlaying: false, musicOffSeconds: 60).Should().BeTrue();
        Updater.ShouldPauseForAfk(usesLocalMedia: true, isAfk: true, isMusicPlaying: false, musicOffSeconds: 60).Should().BeFalse();
    }

    [Fact]
    public void ComingBackFromAfk_ForcesAResend()
    {
        Updater.ShouldResendOnAfkExit(wasAfk: true, isAfkNow: false).Should().BeTrue();
    }

    [Fact]
    public void StayingAfk_DoesNotResend()
    {
        Updater.ShouldResendOnAfkExit(wasAfk: true, isAfkNow: true).Should().BeFalse();
    }

    [Fact]
    public void GoingAfk_DoesNotResend()
    {
        Updater.ShouldResendOnAfkExit(wasAfk: false, isAfkNow: true).Should().BeFalse();
    }

    [Fact]
    public void StayingActive_DoesNotResend()
    {
        Updater.ShouldResendOnAfkExit(wasAfk: false, isAfkNow: false).Should().BeFalse();
    }
}

public class UpdaterTitleFlowTests
{
    private readonly IChatGui _chatGui = Substitute.For<IChatGui>();
    private readonly ICallGateSubscriber<int, string, object> _setTitle = Substitute.For<ICallGateSubscriber<int, string, object>>();
    private readonly ICallGateSubscriber<int, object> _clearTitle = Substitute.For<ICallGateSubscriber<int, object>>();

    private Updater MakeUpdater(string template)
    {
        var pluginInterface = Substitute.For<IDalamudPluginInterface>();
        pluginInterface.GetIpcSubscriber<int, string, object>("Honorific.SetCharacterTitle").Returns(_setTitle);
        pluginInterface.GetIpcSubscriber<int, object>("Honorific.ClearCharacterTitle").Returns(_clearTitle);
        var config = new Config([new ActivityConfig { Name = "Test", TitleTemplate = template }]);
        config.Initialize(pluginInterface);

        var framework = Substitute.For<IFramework>();
        framework.RunOnFrameworkThread(Arg.Any<Action>())
            .Returns(ci => { ci.Arg<Action>()(); return Task.CompletedTask; });
        var clientState = Substitute.For<IClientState>();
        clientState.IsLoggedIn.Returns(true);
        var objectTable = Substitute.For<IObjectTable>();
        objectTable.LocalPlayer.Returns(Substitute.For<IPlayerCharacter>());
        var nearbyWatcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), objectTable, Substitute.For<IHonorificTitleReader>(), new RecentTitleCache());
        var pollingService = new SpotifyPollingService(config, Substitute.For<IPluginLog>(), new ChatNotifier(_chatGui, framework));

        return new Updater(_chatGui, config, framework, pluginInterface, Substitute.For<IPluginLog>(), clientState, objectTable,
            Substitute.For<ICondition>(), new PlaybackState(), Substitute.For<INotificationManager>(), nearbyWatcher, pollingService);
    }

    private static SpotifyPollResult Playing() => new(new FullTrack { Id = "track1", Name = "Song", DurationMs = 200_000 }, 1000);

    [Fact]
    public void PlayingTrack_SendsItsTitle()
    {
        using var updater = MakeUpdater("{{ Activity.Name }}");

        updater.ProcessPollResult(Playing(), DateTime.UtcNow);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);

        _setTitle.Received(1).InvokeAction(0, Arg.Is<string>(json => json.Contains("\"Title\":\"Song\"")));
    }

    [Fact]
    public void FailedPolls_HoldTheTitleUntilTheGracePeriodEnds()
    {
        using var updater = MakeUpdater("{{ Activity.Name }}");
        var start = DateTime.UtcNow;
        updater.ProcessPollResult(Playing(), start);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);

        updater.ProcessPollResult(null, start.AddSeconds(1));
        updater.ProcessPollResult(null, start.AddSeconds(30));
        _clearTitle.DidNotReceive().InvokeAction(Arg.Any<int>());

        updater.ProcessPollResult(null, start.AddSeconds(1 + Updater.POLL_FAILURE_GRACE_SECONDS));
        _clearTitle.Received(1).InvokeAction(0);
    }

    [Fact]
    public void TemplateThatFailsAtRuntime_ReportsOnce()
    {
        using var updater = MakeUpdater("{{ Activity.Name | string.truncate }}");

        for (var i = 0; i < 3; i++)
        {
            updater.ProcessPollResult(Playing(), DateTime.UtcNow);
            updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);
        }

        _chatGui.Received(1).PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
        _setTitle.DidNotReceive().InvokeAction(Arg.Any<int>(), Arg.Any<string>());
    }
}

public class UpdaterPerformanceStatsTests
{
    private static SpotifyPollingService MakePollingService()
    {
        var config = new Config();
        config.Initialize(Substitute.For<IDalamudPluginInterface>());
        return new SpotifyPollingService(config, Substitute.For<IPluginLog>(), TestDoubles.ChatNotifier());
    }

    private static Updater MakeUpdater(SpotifyPollingService pollingService, out Config config)
    {
        var pluginInterface = Substitute.For<IDalamudPluginInterface>();
        config = new Config();
        config.Initialize(pluginInterface);
        var nearbyWatcher = new NearbyTitleWatcher(Substitute.For<IFramework>(),
            Substitute.For<IObjectTable>(),
            Substitute.For<IHonorificTitleReader>(),
            new RecentTitleCache());

        return new Updater(
            Substitute.For<IChatGui>(),
            config,
            Substitute.For<IFramework>(),
            pluginInterface,
            Substitute.For<IPluginLog>(),
            Substitute.For<IClientState>(),
            Substitute.For<IObjectTable>(),
            Substitute.For<ICondition>(),
            new PlaybackState(),
            Substitute.For<INotificationManager>(),
            nearbyWatcher,
            pollingService);
    }

    private static APITooManyRequestsException MakeRateLimitException(int retryAfterSeconds) =>
        new(new FakeResponse
        {
            StatusCode = HttpStatusCode.TooManyRequests,
            Headers = new Dictionary<string, string> { ["Retry-After"] = retryAfterSeconds.ToString() },
        });

    [Fact]
    public void GetPerformanceStats_NeverRateLimited_ShowsZeroesAndPlaceholders()
    {
        var updater = MakeUpdater(MakePollingService(), out _);

        var stats = updater.GetPerformanceStats();

        stats.Should().Contain("Plugin version: ");
        stats.Should().Contain("Requests per minute: ");
        stats.Should().Contain("Token refreshes: 0");
        stats.Should().Contain("429s this session: 0");
        stats.Should().Contain("Rate limited: No");
        stats.Should().Contain("Last Retry-After: never");
    }

    [Fact]
    public void GetPerformanceStats_WhileRateLimited_ShowsPauseAndRetryAfter()
    {
        var pollingService = MakePollingService();
        pollingService.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 90));
        var updater = MakeUpdater(pollingService, out _);

        var stats = updater.GetPerformanceStats();

        stats.Should().Contain("429s this session: 1");
        stats.Should().Contain("Rate limited: Yes");
        stats.Should().Contain("Last Retry-After: 90s");
    }

    [Fact]
    public void GetPerformanceStats_ProtectionOff_SaysOff()
    {
        var updater = MakeUpdater(MakePollingService(), out _);

        updater.GetPerformanceStats().Should().Contain("Rate limit protection: Off");
    }

    [Fact]
    public void GetPerformanceStats_ProtectionOn_ShowsCurrentInterval()
    {
        var updater = MakeUpdater(MakePollingService(), out var config);
        config.RateLimitProtection = true;

        updater.GetPerformanceStats().Should().Contain("Rate limit protection: On (current interval: 2s)");
    }

    [Fact]
    public void GetPerformanceStats_LabelsTrackCountAsSession()
    {
        var updater = MakeUpdater(MakePollingService(), out _);

        var stats = updater.GetPerformanceStats();

        stats.Should().Contain("Unique tracks this session: 0");
        stats.Should().NotContain("Unique tracks today");
    }
}

public class UpdaterDiagnosticReportTests
{
    private static Updater MakeUpdater(out Config config, out SpotifyPollingService pollingService, out NearbyTitleWatcher watcher)
    {
        var pluginInterface = Substitute.For<IDalamudPluginInterface>();
        config = new Config(ActivityConfig.GetDefaults());
        config.Initialize(pluginInterface);
        pollingService = new SpotifyPollingService(config, Substitute.For<IPluginLog>(), TestDoubles.ChatNotifier());
        watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(),
            Substitute.For<IObjectTable>(),
            Substitute.For<IHonorificTitleReader>(),
            new RecentTitleCache());

        return new Updater(
            Substitute.For<IChatGui>(),
            config,
            Substitute.For<IFramework>(),
            pluginInterface,
            Substitute.For<IPluginLog>(),
            Substitute.For<IClientState>(),
            Substitute.For<IObjectTable>(),
            Substitute.For<ICondition>(),
            new PlaybackState(),
            Substitute.For<INotificationManager>(),
            watcher,
            pollingService);
    }

    [Fact]
    public void Report_NeverContainsSecrets()
    {
        var updater = MakeUpdater(out var config, out _, out _);
        config.SpotifyClientId = "SENTINEL_CLIENT_ID_1234";
        config.SpotifyRefreshToken = "SENTINEL_REFRESH_TOKEN_5678";

        var json = updater.GetDiagnosticReportJson();

        json.Should().NotContain("SENTINEL_CLIENT_ID_1234");
        json.Should().NotContain("SENTINEL_REFRESH_TOKEN_5678");
    }

    [Fact]
    public void Report_IsValidJsonWithExpectedSections()
    {
        var updater = MakeUpdater(out _, out _, out _);

        var json = updater.GetDiagnosticReportJson();

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        foreach (var section in new[] { "meta", "config", "authentication", "api", "rateLimit", "templateCache", "nearby", "music", "player", "events" })
        {
            root.TryGetProperty(section, out _).Should().BeTrue($"section '{section}' should exist");
        }
        root.GetProperty("config").TryGetProperty("ActivityConfigs", out _).Should().BeTrue();
    }

    [Fact]
    public void Report_IncludesRateLimitStateAndEvents()
    {
        var updater = MakeUpdater(out _, out var pollingService, out _);
        pollingService.HandleRateLimit(new APITooManyRequestsException(new FakeResponse
        {
            StatusCode = HttpStatusCode.TooManyRequests,
            Headers = new Dictionary<string, string> { ["Retry-After"] = "90" },
        }));

        var json = updater.GetDiagnosticReportJson();

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        root.GetProperty("rateLimit").GetProperty("count429").GetInt32().Should().Be(1);
        root.GetProperty("rateLimit").GetProperty("lastRetryAfterSeconds").GetDouble().Should().Be(90);
        root.GetProperty("events").GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public void Report_IncludesRateLimitProtectionState()
    {
        var updater = MakeUpdater(out var config, out _, out _);
        config.RateLimitProtection = true;

        var json = updater.GetDiagnosticReportJson();

        using var doc = JsonDocument.Parse(json);
        var rateLimit = doc.RootElement.GetProperty("rateLimit");
        rateLimit.GetProperty("protectionEnabled").GetBoolean().Should().BeTrue();
        rateLimit.GetProperty("currentPollIntervalSeconds").GetDouble().Should().Be(2.0);
    }

    [Fact]
    public void BuildNearbySection_AnonymizesNamesConsistently()
    {
        var cache = new RecentTitleCache();
        var now = new DateTime(2026, 7, 9, 12, 0, 0);
        cache.Record(new NearbyPlayerId("Test Player", 1), "Some Song Title", now);
        var history = new List<NearbyPlayerEntry>
        {
            new() { CharacterName = "Test Player", HomeWorldId = 1, RawTitle = "Some Song Title", LastSeen = now },
            new() { CharacterName = "Other Tester", HomeWorldId = 1, RawTitle = "Other Song", LastSeen = now },
        };

        var section = Updater.BuildNearbySection(history, cache, now, watcherEnabled: true);
        var json = JsonSerializer.Serialize(section);

        json.Should().NotContain("Test Player");
        json.Should().NotContain("Other Tester");
        json.Should().Contain("player1");
        json.Should().Contain("player2");
        System.Text.RegularExpressions.Regex.Matches(json, "player1").Count.Should().Be(2);
    }

    [Fact]
    public void Report_UsesSessionKeyForTrackCount()
    {
        var updater = MakeUpdater(out _, out _, out _);

        var json = updater.GetDiagnosticReportJson();

        using var doc = JsonDocument.Parse(json);
        var music = doc.RootElement.GetProperty("music");
        music.TryGetProperty("uniqueTracksSession", out _).Should().BeTrue();
        music.TryGetProperty("uniqueTracksToday", out _).Should().BeFalse();
    }
}
