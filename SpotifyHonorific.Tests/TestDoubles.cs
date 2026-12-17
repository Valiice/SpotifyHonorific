using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using NSubstitute;
using SpotifyAPI.Web;
using SpotifyAPI.Web.Http;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Updaters;
using System.Net;

namespace SpotifyHonorific.Tests;

internal static class TestDoubles
{
    public static IFramework InlineFramework()
    {
        var framework = Substitute.For<IFramework>();
        framework.RunOnFrameworkThread(Arg.Any<Action>())
            .Returns(ci => { ci.Arg<Action>()(); return Task.CompletedTask; });
        return framework;
    }

    public static ChatNotifier ChatNotifier(IChatGui? chatGui = null)
        => new(chatGui ?? Substitute.For<IChatGui>(), InlineFramework());

    public static Config LoggedInConfig(params ActivityConfig[] activityConfigs)
    {
        var config = new Config([.. activityConfigs]);
        config.Initialize(Substitute.For<IDalamudPluginInterface>());
        config.SpotifyClientId = "client-id";
        config.SpotifyRefreshToken = "refresh-token";
        return config;
    }

    public static APIUnauthorizedException Unauthorized() => new(new FakeResponse { StatusCode = HttpStatusCode.Unauthorized });

    public static SpotifyPollingService SeamedPollingService(Queue<ISpotifyClient> clients, IChatGui? chatGui = null)
    {
        return new SpotifyPollingService(
            LoggedInConfig(),
            Substitute.For<IPluginLog>(),
            ChatNotifier(chatGui),
            (_, _, _) => Task.FromResult(new PKCETokenResponse
            {
                AccessToken = "access-token",
                RefreshToken = "refresh-token",
                ExpiresIn = 3600,
                CreatedAt = DateTime.Now,
            }),
            _ => clients.Dequeue());
    }

    public static ISpotifyClient PlayerClient(Func<CurrentlyPlaying> respond)
    {
        var player = Substitute.For<IPlayerClient>();
        player.GetCurrentlyPlaying(Arg.Any<PlayerCurrentlyPlayingRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(respond()));
        var client = Substitute.For<ISpotifyClient>();
        client.Player.Returns(player);
        return client;
    }

    public static APITooManyRequestsException RateLimitException(int retryAfterSeconds) =>
        new(new FakeResponse
        {
            StatusCode = HttpStatusCode.TooManyRequests,
            Headers = new Dictionary<string, string> { ["Retry-After"] = retryAfterSeconds.ToString() },
        });

    public static Updater Updater(Config config, SpotifyPollingService pollingService, NearbyTitleWatcher? watcher = null)
        => new(
            Substitute.For<IChatGui>(),
            config,
            Substitute.For<IFramework>(),
            Substitute.For<IDalamudPluginInterface>(),
            Substitute.For<IPluginLog>(),
            Substitute.For<IClientState>(),
            Substitute.For<IObjectTable>(),
            Substitute.For<ICondition>(),
            new PlaybackState(),
            Substitute.For<INotificationManager>(),
            watcher ?? new NearbyTitleWatcher(Substitute.For<IFramework>(), Substitute.For<IObjectTable>(), Substitute.For<IHonorificTitleReader>(), new RecentTitleCache()),
            pollingService);
}

internal sealed class FakeResponse : IResponse
{
    public object? Body { get; init; }
    public IReadOnlyDictionary<string, string> Headers { get; init; } = new Dictionary<string, string>();
    public HttpStatusCode StatusCode { get; init; }
    public string? ContentType { get; init; }
}
