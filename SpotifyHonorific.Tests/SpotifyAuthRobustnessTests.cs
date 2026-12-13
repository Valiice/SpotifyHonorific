using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FluentAssertions;
using NSubstitute;
using SpotifyAPI.Web;
using SpotifyAPI.Web.Http;
using SpotifyHonorific.Core;
using System.Net;

namespace SpotifyHonorific.Tests;

public class SpotifyAuthRobustnessTests
{
    private const string StoredToken = "refresh-token";

    private readonly Config _config = new();
    private int _refreshCalls;
    private int _clientsBuilt;

    public SpotifyAuthRobustnessTests()
    {
        _config.Initialize(Substitute.For<IDalamudPluginInterface>());
        _config.SpotifyClientId = "client-id";
        _config.SpotifyRefreshToken = StoredToken;
    }

    private static ChatNotifier MakeChatNotifier()
    {
        var framework = Substitute.For<IFramework>();
        framework.RunOnFrameworkThread(Arg.Any<Action>())
            .Returns(ci => { ci.Arg<Action>()(); return Task.CompletedTask; });
        return new ChatNotifier(Substitute.For<IChatGui>(), framework);
    }

    private static PKCETokenResponse Token(string refreshToken = "rotated-token", int expiresIn = 3600) => new()
    {
        AccessToken = "access-token",
        RefreshToken = refreshToken,
        ExpiresIn = expiresIn,
        CreatedAt = DateTime.Now,
    };

    private SpotifyPollingService MakeService(Func<Task<PKCETokenResponse>> refresh, Func<ISpotifyClient>? client = null)
        => new(_config, Substitute.For<IPluginLog>(), MakeChatNotifier(),
            (_, _, _) => { _refreshCalls++; return refresh(); },
            _ => { _clientsBuilt++; return client?.Invoke() ?? PlayingClient(); });

    private static ISpotifyClient ClientThat(Func<CurrentlyPlaying> respond)
    {
        var player = Substitute.For<IPlayerClient>();
        player.GetCurrentlyPlaying(Arg.Any<PlayerCurrentlyPlayingRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(respond()));
        var client = Substitute.For<ISpotifyClient>();
        client.Player.Returns(player);
        return client;
    }

    private static ISpotifyClient PlayingClient()
        => ClientThat(() => new CurrentlyPlaying { IsPlaying = true, Item = new FullTrack { Id = "t", DurationMs = 1000 }, ProgressMs = 0 });

    private static APIException BadRequest(string body)
        => new(new FakeResponse { StatusCode = HttpStatusCode.BadRequest, Body = body });

    [Fact]
    public async Task RefreshFinishingAfterANewLogin_DoesNotOverwriteTheNewToken()
    {
        var service = MakeService(() =>
        {
            _config.SpotifyRefreshToken = "token-from-new-login";
            return Task.FromResult(Token());
        });

        await service.GetCurrentlyPlayingTrackAsync();

        _config.SpotifyRefreshToken.Should().Be("token-from-new-login");
        service.GetEventSnapshot().Should().Contain(e => e.Kind == "refreshSuperseded");
    }

    [Fact]
    public async Task RejectedRefreshAfterANewLogin_DoesNotWipeTheNewToken()
    {
        var service = MakeService(() =>
        {
            _config.SpotifyRefreshToken = "token-from-new-login";
            throw BadRequest("""{"error":"invalid_grant"}""");
        });

        await service.GetCurrentlyPlayingTrackAsync();

        _config.SpotifyRefreshToken.Should().Be("token-from-new-login");
    }

    [Theory]
    [InlineData("""{"error":"invalid_grant","error_description":"Invalid refresh token"}""")]
    [InlineData("""{"error":"invalid_client","error_description":"Invalid client"}""")]
    public async Task RevokedLogin_ClearsTheStoredToken(string body)
    {
        var service = MakeService(() => throw BadRequest(body));

        await service.GetCurrentlyPlayingTrackAsync();

        _config.SpotifyRefreshToken.Should().BeEmpty();
    }

    [Fact]
    public async Task OtherBadRequest_KeepsTheLoginAndWaitsBeforeRetrying()
    {
        var service = MakeService(() => throw BadRequest("""{"error":"server_error"}"""));

        await service.GetCurrentlyPlayingTrackAsync();
        await service.GetCurrentlyPlayingTrackAsync();

        _config.SpotifyRefreshToken.Should().Be(StoredToken);
        _refreshCalls.Should().Be(1, "a failed refresh waits before trying again instead of retrying every poll");
    }

    [Fact]
    public async Task ResetClient_LiftsTheRefreshBackoff()
    {
        var fail = true;
        var service = MakeService(() => fail ? throw new HttpRequestException("down") : Task.FromResult(Token()));

        await service.GetCurrentlyPlayingTrackAsync();
        fail = false;
        service.ResetClient();
        var result = await service.GetCurrentlyPlayingTrackAsync();

        result.Should().NotBeNull();
        _refreshCalls.Should().Be(2);
    }

    [Fact]
    public async Task TokenExpiry_ComesFromSpotifysExpiresIn()
    {
        var service = MakeService(() => Task.FromResult(Token(expiresIn: 1)));

        await service.GetCurrentlyPlayingTrackAsync();
        await service.GetCurrentlyPlayingTrackAsync();

        _refreshCalls.Should().Be(2, "an already expired token is refreshed again");
    }

    [Fact]
    public async Task ShortLivedToken_IsStillReusedForHalfItsLife()
    {
        var service = MakeService(() => Task.FromResult(Token(expiresIn: 300)));

        await service.GetCurrentlyPlayingTrackAsync();
        await service.GetCurrentlyPlayingTrackAsync();

        _refreshCalls.Should().Be(1, "a lifetime shorter than the margin must not mean a refresh on every poll");
    }

    [Fact]
    public async Task FreshToken_IsReusedAcrossPolls()
    {
        var service = MakeService(() => Task.FromResult(Token()));

        await service.GetCurrentlyPlayingTrackAsync();
        await service.GetCurrentlyPlayingTrackAsync();

        _refreshCalls.Should().Be(1);
    }

    [Fact]
    public async Task TokenRefresh_DoesNotBumpTheConfigRevision()
    {
        var service = MakeService(() => Task.FromResult(Token()));
        var revision = _config.Revision;

        await service.GetCurrentlyPlayingTrackAsync();

        _config.Revision.Should().Be(revision, "a revision bump drops the title action until the next poll");
        _config.SpotifyRefreshToken.Should().Be("rotated-token");
    }

    [Fact]
    public async Task NetworkDrop_KeepsTheClientAndDoesNotRefreshAgain()
    {
        var calls = 0;
        var service = MakeService(() => Task.FromResult(Token()), () => ClientThat(() =>
        {
            calls++;
            throw new HttpRequestException("no route");
        }));

        var first = await service.GetCurrentlyPlayingTrackAsync();
        var second = await service.GetCurrentlyPlayingTrackAsync();

        first.Should().BeNull();
        second.Should().BeNull();
        calls.Should().Be(2, "each poll tries once and never retries inside the poll");
        _refreshCalls.Should().Be(1);
        service.LastError.Should().Contain("Could not reach Spotify");
    }

    [Fact]
    public async Task RateLimitOnRefresh_ArmsTheGate()
    {
        var service = MakeService(() => throw new APITooManyRequestsException(new FakeResponse
        {
            StatusCode = HttpStatusCode.TooManyRequests,
            Headers = new Dictionary<string, string> { ["Retry-After"] = "30" },
        }));

        await service.GetCurrentlyPlayingTrackAsync();

        service.RateLimit429Count.Should().Be(1);
        service.RateLimitGate.IsActive(DateTime.Now).Should().BeTrue();
    }

    [Fact]
    public async Task SuccessfulPoll_ClearsTheLastError()
    {
        var fail = true;
        var service = MakeService(() => Task.FromResult(Token()), () => ClientThat(() => fail
            ? throw new HttpRequestException("no route")
            : new CurrentlyPlaying { IsPlaying = false }));

        await service.GetCurrentlyPlayingTrackAsync();
        fail = false;
        await service.GetCurrentlyPlayingTrackAsync();

        service.LastError.Should().BeNull();
    }

    [Fact]
    public async Task CallersHoldingTheSameRejectedClient_ShareOneRefresh()
    {
        var service = MakeService(() => Task.FromResult(Token()));
        var stale = await service.GetAuthenticatedClientAsync();
        var unauthorized = new APIUnauthorizedException(new FakeResponse { StatusCode = HttpStatusCode.Unauthorized });

        Task<int> RejectStaleClient(ISpotifyClient client) => ReferenceEquals(client, stale) ? throw unauthorized : Task.FromResult(1);

        await service.RunWithAuthRetryAsync(stale!, RejectStaleClient);
        await service.RunWithAuthRetryAsync(stale!, RejectStaleClient);

        _refreshCalls.Should().Be(2, "the first rejection refreshes; the second finds the client already replaced");
    }

    [Fact]
    public async Task TokenRejectedEvenAfterRefresh_WaitsBeforeRefreshingAgain()
    {
        var unauthorized = new APIUnauthorizedException(new FakeResponse { StatusCode = HttpStatusCode.Unauthorized });
        var service = MakeService(() => Task.FromResult(Token()), () => ClientThat(() => throw unauthorized));

        await service.GetCurrentlyPlayingTrackAsync();
        await service.GetCurrentlyPlayingTrackAsync();

        _refreshCalls.Should().Be(2, "one refresh to start and one retry, then the backoff holds");
    }

    [Fact]
    public async Task UnexpectedPollError_KeepsTheClient()
    {
        var service = MakeService(() => Task.FromResult(Token()), () => ClientThat(() => throw new InvalidOperationException("odd payload")));

        await service.GetCurrentlyPlayingTrackAsync();
        await service.GetCurrentlyPlayingTrackAsync();

        _refreshCalls.Should().Be(1);
    }

    [Fact]
    public async Task PollAfterDispose_ReturnsWithoutCountingAnError()
    {
        var service = MakeService(() => Task.FromResult(Token()));
        service.Dispose();

        var result = await service.GetCurrentlyPlayingTrackAsync();

        result.Should().BeNull();
        service.ApiErrorCount.Should().Be(0);
    }

    private sealed class FakeResponse : IResponse
    {
        public object? Body { get; init; }
        public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
        public HttpStatusCode StatusCode { get; init; }
        public string? ContentType { get; init; }
    }
}
