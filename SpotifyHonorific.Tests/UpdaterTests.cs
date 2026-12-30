using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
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

public class UpdaterTrackKeyTests
{
    [Fact]
    public void TrackKey_TellsLocalFilesWithoutIdApart()
    {
        var first = new FullTrack { Uri = "spotify:local:::first_recording:120" };
        var second = new FullTrack { Uri = "spotify:local:::second_recording:95" };

        Updater.TrackKey(first).Should().NotBe(Updater.TrackKey(second));
    }

    [Fact]
    public void TrackKey_UsesSpotifyIdWhenPresent()
    {
        Updater.TrackKey(new FullTrack { Id = "4PTG3Z6ehGkBFwjybzWkR8", Uri = "spotify:track:4PTG3Z6ehGkBFwjybzWkR8" }).Should().Be("4PTG3Z6ehGkBFwjybzWkR8");
    }

}

public class UpdaterTimerTests
{
    [Fact]
    public void TimerElapsed_AccumulatesUntilTheIntervalThenResets()
    {
        var timer = 0.0;

        Updater.TimerElapsed(ref timer, 0.3, 0.5).Should().BeFalse();
        timer.Should().BeApproximately(0.3, 0.0001);

        Updater.TimerElapsed(ref timer, 0.2, 0.5).Should().BeTrue();
        timer.Should().Be(0);
    }

    [Fact]
    public void StreakSeconds_CountsFromTheFirstHitAndResetsWhenItEnds()
    {
        DateTime? since = null;
        var start = new DateTime(2026, 12, 17, 12, 0, 0);

        Updater.StreakSeconds(ref since, true, start).Should().Be(0);
        Updater.StreakSeconds(ref since, true, start.AddSeconds(5)).Should().Be(5);
        Updater.StreakSeconds(ref since, false, start.AddSeconds(6)).Should().Be(0);
        since.Should().BeNull();
    }
}

public class RenderThrottleTests
{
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

    [Theory]
    [InlineData(0, PollOutcome.HoldTitle)]
    [InlineData(Grace - 0.001, PollOutcome.HoldTitle)]
    [InlineData(Grace, PollOutcome.Stopped)]
    public void FailedPolls_HoldTheTitleUntilTheGraceEnds(double failureStreakSeconds, PollOutcome expected)
    {
        Updater.ClassifyPoll(null, failureStreakSeconds, Grace).Should().Be(expected);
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

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void OnlyComingBackFromAfk_ForcesAResend(bool wasAfk, bool isAfkNow, bool expected)
    {
        Updater.ShouldResendOnAfkExit(wasAfk, isAfkNow).Should().Be(expected);
    }

}

public class UpdaterTitleFlowTests
{
    private readonly IChatGui _chatGui = Substitute.For<IChatGui>();
    private readonly ICallGateSubscriber<int, string, object> _setTitle = Substitute.For<ICallGateSubscriber<int, string, object>>();
    private readonly ICallGateSubscriber<int, object> _clearTitle = Substitute.For<ICallGateSubscriber<int, object>>();
    private readonly ICondition _condition = Substitute.For<ICondition>();
    private readonly IObjectTable _objectTable = Substitute.For<IObjectTable>();
    private readonly IPlayerCharacter _player = Substitute.For<IPlayerCharacter>();
    private Config _config = null!;

    private Updater MakeUpdater(string template)
    {
        var pluginInterface = Substitute.For<IDalamudPluginInterface>();
        pluginInterface.GetIpcSubscriber<int, string, object>("Honorific.SetCharacterTitle").Returns(_setTitle);
        pluginInterface.GetIpcSubscriber<int, object>("Honorific.ClearCharacterTitle").Returns(_clearTitle);
        _config = new Config([new ActivityConfig { Name = "Test", TitleTemplate = template }]);
        _config.Initialize(pluginInterface);

        var framework = TestDoubles.InlineFramework();
        var clientState = Substitute.For<IClientState>();
        clientState.IsLoggedIn.Returns(true);
        _objectTable.LocalPlayer.Returns(_player);
        var nearbyWatcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), _objectTable, Substitute.For<IHonorificTitleReader>(), new RecentTitleCache());
        var pollingService = new SpotifyPollingService(_config, Substitute.For<IPluginLog>(), new ChatNotifier(_chatGui, framework));

        return new Updater(_chatGui, _config, framework, pluginInterface, Substitute.For<IPluginLog>(), clientState, _objectTable,
            _condition, new PlaybackState(), Substitute.For<INotificationManager>(), nearbyWatcher, pollingService);
    }

    private static SpotifyPollResult Playing() => new(new FullTrack { Id = "track1", Name = "Song", DurationMs = 200_000 }, 1000);

    private static readonly SpotifyPollResult Stopped = new(null, null);

    private void SendPlayingTitle(Updater updater, DateTime now)
    {
        updater.ProcessPollResult(Playing(), now);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);
    }

    private void FinishLoadScreen()
        => _condition.ConditionChange += Raise.Event<ICondition.ConditionChangeDelegate>(ConditionFlag.BetweenAreas, false);

    [Fact]
    public void FinishedLoadScreen_ResendsTheTitle()
    {
        using var updater = MakeUpdater("{{ Activity.Name }}");
        SendPlayingTitle(updater, DateTime.UtcNow);

        FinishLoadScreen();
        updater.ProcessTitleUpdate(0);

        _setTitle.Received(2).InvokeAction(0, Arg.Any<string>());
    }

    [Fact]
    public void ClearDuringALoadScreen_IsSentWhenTheLoadEnds()
    {
        using var updater = MakeUpdater("{{ Activity.Name }}");
        var start = DateTime.UtcNow;
        SendPlayingTitle(updater, start);

        _objectTable.LocalPlayer.Returns((IPlayerCharacter?)null);
        updater.ProcessPollResult(Stopped, start.AddSeconds(1));
        _clearTitle.DidNotReceive().InvokeAction(Arg.Any<int>());

        _objectTable.LocalPlayer.Returns(_player);
        FinishLoadScreen();
        _clearTitle.Received(1).InvokeAction(0);
    }

    [Fact]
    public void LocalMode_ShortStopBetweenSongs_KeepsTheTitle()
    {
        using var updater = MakeUpdater("{{ Activity.Name }}");
        _config.SongSource = SongSource.LocalSpotify;
        var start = DateTime.UtcNow;
        SendPlayingTitle(updater, start);

        updater.ProcessPollResult(Stopped, start.AddSeconds(1));
        updater.ProcessPollResult(Stopped, start.AddSeconds(3));
        _clearTitle.DidNotReceive().InvokeAction(Arg.Any<int>());

        updater.ProcessPollResult(Stopped, start.AddSeconds(1 + Updater.LOCAL_STOP_GRACE_SECONDS));
        _clearTitle.Received(1).InvokeAction(0);
    }

    [Fact]
    public void HonorificNotReady_WarnsOnce()
    {
        using var updater = MakeUpdater("{{ Activity.Name }}");
        _setTitle.When(s => s.InvokeAction(Arg.Any<int>(), Arg.Any<string>())).Do(_ => throw new IpcNotReadyError("Honorific.SetCharacterTitle"));

        for (var i = 0; i < 3; i++) SendPlayingTitle(updater, DateTime.UtcNow);

        updater.HonorificMissing.Should().BeTrue();
        _chatGui.Received(1).PrintError(Arg.Is<string>(s => s.Contains("Honorific is not installed")), Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void SavedConfigChange_RebuildsTheTitleOnTheNextPoll()
    {
        using var updater = MakeUpdater("{{ Activity.Name }}");
        SendPlayingTitle(updater, DateTime.UtcNow);

        _config.ActivityConfigs[0].TitleTemplate = "Now {{ Activity.Name }}";
        _config.Save();
        updater.CheckConfigRevision();
        SendPlayingTitle(updater, DateTime.UtcNow);

        _setTitle.Received(1).InvokeAction(0, Arg.Is<string>(json => json.Contains("\"Title\":\"Now Song\"")));
    }

    [Fact]
    public void PlayingTrack_SendsItsTitle()
    {
        using var updater = MakeUpdater("{{ Activity.Name }}");

        updater.ProcessPollResult(Playing(), DateTime.UtcNow);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);

        _setTitle.Received(1).InvokeAction(0, Arg.Is<string>(json => json.Contains("\"Title\":\"Song\"")));
    }

    [Fact]
    public void StaticTemplate_SendsTheNextSong()
    {
        using var updater = MakeUpdater("{{ Activity.Name }}");

        updater.ProcessPollResult(Playing(), DateTime.UtcNow);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);
        updater.ProcessPollResult(new(new FullTrack { Id = "track2", Name = "Next", DurationMs = 200_000 }, 1000), DateTime.UtcNow);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);

        _setTitle.Received(1).InvokeAction(0, Arg.Is<string>(json => json.Contains("\"Title\":\"Next\"")));
    }

    [Theory]
    [InlineData("{{ Activity.Name }}", 1)]
    [InlineData("{{ Activity.Name }} {{ Activity.DurationMs }}", 2)]
    public void LateLength_ResendsOnlyWhenTheTitleChanges(string template, int expectedSends)
    {
        using var updater = MakeUpdater(template);

        updater.ProcessPollResult(new(new FullTrack { Id = "local:Song:0", Name = "Song", DurationMs = 0 }, 0), DateTime.UtcNow);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);
        updater.ProcessPollResult(new(new FullTrack { Id = "local:Song:200000", Name = "Song", DurationMs = 200_000 }, 0), DateTime.UtcNow);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);

        _setTitle.Received(expectedSends).InvokeAction(0, Arg.Any<string>());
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
    public void SlowTemplate_StaysOffThroughConfigSavesUntilTheNextSong()
    {
        using var updater = MakeUpdater(
            "{{ if Activity.ProgressMs < 60000 }}{{ \"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa!\" | regex.match \"^(a+)+$\" }}{{ end }}{{ Activity.Name }}");
        SendPlayingTitle(updater, DateTime.UtcNow);

        _config.Save();
        updater.CheckConfigRevision();
        updater.ProcessPollResult(Playing() with { ProgressMs = 100_000 }, DateTime.UtcNow);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);
        _setTitle.DidNotReceive().InvokeAction(Arg.Any<int>(), Arg.Any<string>());

        updater.ProcessPollResult(new(new FullTrack { Id = "track2", Name = "Next", DurationMs = 200_000 }, 100_000), DateTime.UtcNow);
        updater.ProcessTitleUpdate(Updater.TEXT_RENDER_INTERVAL_SECONDS);
        _setTitle.Received(1).InvokeAction(0, Arg.Is<string>(json => json.Contains("\"Title\":\"Next\"")));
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
        config = new Config();
        config.Initialize(Substitute.For<IDalamudPluginInterface>());
        return TestDoubles.Updater(config, pollingService);
    }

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
        pollingService.HandleRateLimit(TestDoubles.RateLimitException(retryAfterSeconds: 90));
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
        config = new Config(ActivityConfig.GetDefaults());
        config.Initialize(Substitute.For<IDalamudPluginInterface>());
        pollingService = new SpotifyPollingService(config, Substitute.For<IPluginLog>(), TestDoubles.ChatNotifier());
        watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), Substitute.For<IObjectTable>(), Substitute.For<IHonorificTitleReader>(), new RecentTitleCache());
        return TestDoubles.Updater(config, pollingService, watcher);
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
        foreach (var section in new[] { "meta", "config", "authentication", "api", "rateLimit", "nearby", "music", "player", "events" })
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
            new() { CharacterName = "Test Player", HomeWorldId = 2, RawTitle = "Third Song", LastSeen = now },
        };

        var section = Updater.BuildNearbySection(history, cache, now, watcherEnabled: true);
        var json = JsonSerializer.Serialize(section);

        json.Should().NotContain("Test Player");
        json.Should().NotContain("Other Tester");
        json.Should().Contain("player1");
        json.Should().Contain("player2");
        json.Should().Contain("player3");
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
