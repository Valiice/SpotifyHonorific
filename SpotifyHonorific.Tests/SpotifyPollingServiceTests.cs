using Dalamud.Configuration;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FluentAssertions;
using NSubstitute;
using SpotifyAPI.Web;
using SpotifyAPI.Web.Http;
using SpotifyHonorific.Core;
using System.Net;

namespace SpotifyHonorific.Tests;

public class SpotifyPollingServiceTests
{
    private static SpotifyPollingService MakeService(out Config config, IPluginLog? pluginLog = null, IChatGui? chatGui = null)
    {
        config = new Config();
        config.Initialize(Substitute.For<IDalamudPluginInterface>());
        return new SpotifyPollingService(
            config,
            pluginLog ?? Substitute.For<IPluginLog>(),
            TestDoubles.ChatNotifier(chatGui ?? Substitute.For<IChatGui>()));
    }

    private static SpotifyPollingService MakeService(IPluginLog? pluginLog = null, IChatGui? chatGui = null)
        => MakeService(out _, pluginLog, chatGui);

    private static APITooManyRequestsException MakeRateLimitException(int retryAfterSeconds) =>
        new(new FakeResponse
        {
            StatusCode = HttpStatusCode.TooManyRequests,
            Headers = new Dictionary<string, string> { ["Retry-After"] = retryAfterSeconds.ToString() },
        });

    [Fact]
    public async Task GetCurrentlyPlayingTrack_WhileRateLimited_SkipsThePollEntirely()
    {
        var pluginLog = Substitute.For<IPluginLog>();
        var service = MakeService(pluginLog);
        service.RateLimitGate.Activate(TimeSpan.FromSeconds(30), DateTime.UtcNow);

        var result = await service.GetCurrentlyPlayingTrackAsync();

        result.Should().BeNull();
        service.ApiErrorCount.Should().Be(0);
        pluginLog.DidNotReceive().Warning(Arg.Any<string>());
    }

    [Fact]
    public void HandleRateLimit_FirstHit_AnnouncesInChatEvenWithoutDebugLogging()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));

        chatGui.Received(1).PrintError(
            Arg.Is<string>(s => s.Contains("rate limit", StringComparison.OrdinalIgnoreCase)),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void HandleRateLimit_RepeatedHits_AnnounceOnlyOnce()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));
        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 60));

        chatGui.Received(1).PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void HandleRateLimit_AfterSuccessfulPoll_AnnouncesTheNextEpisode()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));
        service.RecordPollSuccess();
        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));

        chatGui.Received(2).PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void HandleRateLimit_ExplainsTheLimitAndDuration()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));

        chatGui.Received(1).PrintError(
            Arg.Is<string>(s => s.Contains("Spotify-side limit") && s.Contains("30s")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void RecordPollSuccess_AfterAnnouncedEpisode_AnnouncesResumeOnce()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));
        service.RecordPollSuccess();
        service.RecordPollSuccess();

        chatGui.Received(1).Print(
            Arg.Is<string>(s => s.Contains("polling resumed")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void RecordPollSuccess_WithoutEpisode_PrintsNothing()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        service.RecordPollSuccess();

        chatGui.DidNotReceive().Print(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void RecordPollSuccess_AfterEpisode_ResetsGateEscalation()
    {
        var service = MakeService();
        service.RateLimitGate.Activate(TimeSpan.Zero, DateTime.UtcNow);
        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));

        service.RecordPollSuccess();

        service.RateLimitGate.FallbackEscalationCount.Should().Be(0);
    }

    [Theory]
    [InlineData(30, "30s")]
    [InlineData(89, "89s")]
    [InlineData(90, "2m")]
    [InlineData(2700, "45m")]
    [InlineData(9000, "2h 30m")]
    public void FormatPause_FormatsHumanReadably(int seconds, string expected)
    {
        SpotifyPollingService.FormatPause(TimeSpan.FromSeconds(seconds)).Should().Be(expected);
    }

    [Fact]
    public void HandleRateLimit_RecordsARateLimitedEvent()
    {
        var service = MakeService();

        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));

        var events = service.GetEventSnapshot();
        events.Should().ContainSingle(e => e.Kind == "rateLimited" && e.Detail == "30s");
    }

    [Fact]
    public void EventRing_CapsAtOneHundredNewestKept()
    {
        var service = MakeService();

        for (var i = 1; i <= 120; i++)
        {
            service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: i));
        }

        var events = service.GetEventSnapshot();
        events.Should().HaveCount(100);
        events[0].Detail.Should().Be("21s");
        events[^1].Detail.Should().Be("120s");
    }

    [Fact]
    public void NewService_HasNoRateLimitHistory()
    {
        var service = MakeService();

        service.RateLimit429Count.Should().Be(0);
        service.LastRetryAfter.Should().BeNull();
        service.TokenRefreshCount.Should().Be(0);
    }

    [Fact]
    public void HandleRateLimit_CountsHitsAndRemembersRetryAfter()
    {
        var service = MakeService();

        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));
        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 90));

        service.RateLimit429Count.Should().Be(2);
        service.LastRetryAfter.Should().Be(TimeSpan.FromSeconds(90));
    }

    [Fact]
    public void HandleRateLimit_FirstHit_AutoEnablesRateLimitProtection()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(out var config, chatGui: chatGui);

        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));

        config.RateLimitProtection.Should().BeTrue();
        chatGui.Received(1).Print(
            Arg.Is<string>(s => s.Contains("Rate limit protection")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void HandleRateLimit_RepeatedHits_PrintAutoEnableLineOnlyOnce()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));
        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 60));

        chatGui.Received(1).Print(
            Arg.Is<string>(s => s.Contains("Rate limit protection")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void HandleRateLimit_ProtectionAlreadyOn_DoesNotPrintAutoEnableLine()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(out var config, chatGui: chatGui);
        config.RateLimitProtection = true;

        service.HandleRateLimit(MakeRateLimitException(retryAfterSeconds: 30));

        chatGui.DidNotReceive().Print(
            Arg.Is<string>(s => s.Contains("Rate limit protection")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    private static SpotifyPollingService MakeSeamedService(Queue<ISpotifyClient> clients, IChatGui? chatGui = null)
    {
        var config = new Config();
        config.Initialize(Substitute.For<IDalamudPluginInterface>());
        config.SpotifyClientId = "client-id";
        config.SpotifyRefreshToken = "refresh-token";

        return new SpotifyPollingService(
            config,
            Substitute.For<IPluginLog>(),
            TestDoubles.ChatNotifier(chatGui ?? Substitute.For<IChatGui>()),
            (_, _, _) => Task.FromResult(new PKCETokenResponse
            {
                AccessToken = "access-token",
                RefreshToken = "refresh-token",
                ExpiresIn = 3600,
                CreatedAt = DateTime.Now,
            }),
            _ => clients.Dequeue());
    }

    [Fact]
    public async Task Refresh_WhenSavingFails_KeepsTheRotatedLogin()
    {
        var pluginInterface = Substitute.For<IDalamudPluginInterface>();
        var config = new Config();
        config.Initialize(pluginInterface);
        config.SpotifyClientId = "client-id";
        config.SpotifyRefreshToken = "old-token";
        pluginInterface.When(p => p.SavePluginConfig(Arg.Any<IPluginConfiguration>())).Do(_ => throw new IOException("disk full"));
        var service = new SpotifyPollingService(config, Substitute.For<IPluginLog>(), TestDoubles.ChatNotifier(),
            (_, _, _) => Task.FromResult(new PKCETokenResponse { AccessToken = "access-token", RefreshToken = "rotated-token", ExpiresIn = 3600 }),
            _ => Substitute.For<ISpotifyClient>());

        var client = await service.GetAuthenticatedClientAsync();

        client.Should().NotBeNull();
        config.SpotifyRefreshToken.Should().Be("rotated-token");
    }

    private static ISpotifyClient MakeClient(Func<CurrentlyPlaying> respond)
    {
        var player = Substitute.For<IPlayerClient>();
        player.GetCurrentlyPlaying(Arg.Any<PlayerCurrentlyPlayingRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(respond()));

        var client = Substitute.For<ISpotifyClient>();
        client.Player.Returns(player);
        return client;
    }

    private static ISpotifyClient MakeUnauthorizedClient()
        => MakeClient(() => throw new APIUnauthorizedException(
            new FakeResponse { StatusCode = HttpStatusCode.Unauthorized }));

    private static ISpotifyClient MakePlayingClient(string trackId)
        => MakeClient(() => new CurrentlyPlaying
        {
            IsPlaying = true,
            Item = new FullTrack { Id = trackId, Name = "Song", DurationMs = 200_000 },
            ProgressMs = 1000,
        });

    [Fact]
    public async Task Poll_SpuriousUnauthorized_RecoversWithoutSurfacingAnError()
    {
        var clients = new Queue<ISpotifyClient>([MakeUnauthorizedClient(), MakePlayingClient("track1")]);
        var service = MakeSeamedService(clients);

        var result = await service.GetCurrentlyPlayingTrackAsync();

        result.Should().NotBeNull();
        result!.Track!.Id.Should().Be("track1");
        service.ApiErrorCount.Should().Be(0);
        service.AuthRetryCount.Should().Be(1);
        service.AuthRecoveredCount.Should().Be(1);
    }

    [Fact]
    public async Task Poll_SpuriousUnauthorized_MintsAFreshTokenBeforeRetrying()
    {
        var clients = new Queue<ISpotifyClient>([MakeUnauthorizedClient(), MakePlayingClient("track1")]);
        var service = MakeSeamedService(clients);

        await service.GetCurrentlyPlayingTrackAsync();

        service.TokenRefreshCount.Should().Be(2);
        clients.Should().BeEmpty("the retry must use the newly built client, not the rejected one");
    }

    [Fact]
    public async Task Poll_SpuriousUnauthorized_ReportsAResultSoTheTitleIsNotCleared()
    {
        var clients = new Queue<ISpotifyClient>([MakeUnauthorizedClient(), MakePlayingClient("track1")]);
        var service = MakeSeamedService(clients);

        var result = await service.GetCurrentlyPlayingTrackAsync();

        result.Should().NotBeNull();
    }

    [Fact]
    public async Task Poll_UnauthorizedTwice_SurfacesTheErrorWithItsStatusCode()
    {
        var clients = new Queue<ISpotifyClient>([MakeUnauthorizedClient(), MakeUnauthorizedClient()]);
        var service = MakeSeamedService(clients);

        var result = await service.GetCurrentlyPlayingTrackAsync();

        result.Should().BeNull();
        service.ApiErrorCount.Should().Be(1);
        service.GetEventSnapshot().Should()
            .ContainSingle(e => e.Kind == "apiError" && e.Detail == "APIUnauthorizedException 401");
        service.AuthRetryCount.Should().Be(1);
        service.AuthRecoveredCount.Should().Be(0);
    }

    [Fact]
    public async Task RunWithAuthRetry_IsNotPollSpecific()
    {
        var clients = new Queue<ISpotifyClient>([MakeUnauthorizedClient(), MakePlayingClient("track1")]);
        var service = MakeSeamedService(clients);
        var stale = await service.GetAuthenticatedClientAsync();
        var attempts = 0;

        var result = await service.RunWithAuthRetryAsync(stale!, client =>
        {
            attempts++;
            return client.Player.GetCurrentlyPlaying(new PlayerCurrentlyPlayingRequest(), CancellationToken.None);
        });

        attempts.Should().Be(2);
        result.Item.Should().BeOfType<FullTrack>();
        service.AuthRecoveredCount.Should().Be(1);
    }

    [Fact]
    public async Task Poll_Successful_DoesNotForceAnExtraRefresh()
    {
        var clients = new Queue<ISpotifyClient>([MakePlayingClient("track1")]);
        var service = MakeSeamedService(clients);

        var result = await service.GetCurrentlyPlayingTrackAsync();

        result!.Track!.Id.Should().Be("track1");
        service.TokenRefreshCount.Should().Be(1);
        service.AuthRetryCount.Should().Be(0);
    }

    [Fact]
    public async Task Poll_SecondPoll_ReusesTheCachedClient()
    {
        // Only one client is queued, so a second creation would throw.
        var clients = new Queue<ISpotifyClient>([MakePlayingClient("track1")]);
        var service = MakeSeamedService(clients);

        await service.GetCurrentlyPlayingTrackAsync();
        var result = await service.GetCurrentlyPlayingTrackAsync();

        result!.Track!.Id.Should().Be("track1");
        service.TokenRefreshCount.Should().Be(1);
    }

    [Fact]
    public void RecordAuthRetry_CountsRetriesAndRecordsEvents()
    {
        var service = MakeService();

        service.RecordAuthRetry();
        service.RecordAuthRetry();

        service.AuthRetryCount.Should().Be(2);
        service.GetEventSnapshot().Should().HaveCount(2).And.OnlyContain(e => e.Kind == "authRetry");
    }

    [Fact]
    public void RecordAuthRetry_NeverAnnouncesOnItsOwn()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        for (var i = 0; i < SpotifyPollingService.TOKEN_CONFLICT_THRESHOLD + 3; i++)
        {
            service.RecordAuthRetry();
        }

        service.AuthRecoveredCount.Should().Be(0);
        chatGui.DidNotReceive().PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void RecordAuthRecovered_BelowThreshold_StaysQuiet()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        for (var i = 0; i < SpotifyPollingService.TOKEN_CONFLICT_THRESHOLD - 1; i++)
        {
            service.RecordAuthRecovered();
        }

        chatGui.DidNotReceive().PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void RecordAuthRecovered_AtThreshold_SaysItRecoveredWithoutBlamingACause()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        for (var i = 0; i < SpotifyPollingService.TOKEN_CONFLICT_THRESHOLD + 3; i++)
        {
            service.RecordAuthRecovered();
        }

        chatGui.Received(1).PrintError(
            Arg.Is<string>(s => s.Contains("recovered automatically") && s.Contains("no action is needed")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void RecordAuthRecovered_SurvivesSuccessfulPolls()
    {
        var chatGui = Substitute.For<IChatGui>();
        var service = MakeService(chatGui: chatGui);

        for (var i = 0; i < SpotifyPollingService.TOKEN_CONFLICT_THRESHOLD; i++)
        {
            service.RecordAuthRecovered();
            service.RecordPollSuccess();
        }

        service.AuthRecoveredCount.Should().Be(SpotifyPollingService.TOKEN_CONFLICT_THRESHOLD);
        chatGui.Received(1).PrintError(
            Arg.Is<string>(s => s.Contains("Client ID")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void ShouldAnnounceError_FirstOccurrence_Announces()
    {
        SpotifyPollingService.ShouldAnnounceError("boom", null, DateTime.MinValue, DateTime.Now, 5)
            .Should().BeTrue();
    }

    [Fact]
    public void ShouldAnnounceError_SameFailureRepeatingWithinCooldown_StaysQuiet()
    {
        var now = DateTime.Now;

        SpotifyPollingService.ShouldAnnounceError("boom", "boom", now, now.AddMinutes(4), 5)
            .Should().BeFalse();
    }

    [Fact]
    public void ShouldAnnounceError_SameFailureAfterCooldown_AnnouncesAgain()
    {
        var now = DateTime.Now;

        SpotifyPollingService.ShouldAnnounceError("boom", "boom", now, now.AddMinutes(5), 5)
            .Should().BeTrue();
    }

    [Fact]
    public void ShouldAnnounceError_DifferentFailure_AnnouncesImmediately()
    {
        var now = DateTime.Now;

        SpotifyPollingService.ShouldAnnounceError("timeout", "boom", now, now.AddSeconds(1), 5)
            .Should().BeTrue();
    }

    [Fact]
    public void DescribeApiError_IncludesTheStatusCode()
    {
        var e = new APIException(new FakeResponse { StatusCode = HttpStatusCode.BadGateway });

        SpotifyPollingService.DescribeApiError(e).Should().Be("APIException 502");
    }

    [Fact]
    public void DescribeApiError_WithoutResponse_FallsBackToTheTypeName()
    {
        SpotifyPollingService.DescribeApiError(new APIException("boom"))
            .Should().Be("APIException");
    }

    [Fact]
    public void Dispose_IsIdempotent()
    {
        var service = MakeService();

        service.Dispose();
        var act = () => service.Dispose();

        act.Should().NotThrow();
    }
}
