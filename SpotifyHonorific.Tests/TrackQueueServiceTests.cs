using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FluentAssertions;
using NSubstitute;
using SpotifyAPI.Web;
using SpotifyAPI.Web.Http;
using SpotifyHonorific.Core;
using System.Net;

namespace SpotifyHonorific.Tests;

public class QueueTrackFromTitleTests
{
    private const string TrackUri = "spotify:track:abc123";

    // A failing call throws 401 for that client only, like a stale token.
    private static ISpotifyClient MakeClient(bool searchFails = false, bool queueFails = false, IReadOnlyList<FullTrack>? results = null)
    {
        var search = Substitute.For<ISearchClient>();
        search.Item(Arg.Any<SearchRequest>(), Arg.Any<CancellationToken>()).Returns(_ => searchFails
            ? throw TestDoubles.Unauthorized()
            : Task.FromResult(new SearchResponse
            {
                Tracks = new Paging<FullTrack, SearchResponse> { Items = [.. results ?? [MakeTrack("Song", TrackUri)]] },
            }));

        var player = Substitute.For<IPlayerClient>();
        player.AddToQueue(Arg.Any<PlayerAddToQueueRequest>(), Arg.Any<CancellationToken>()).Returns(_ => queueFails
            ? throw TestDoubles.Unauthorized()
            : Task.FromResult(true));

        var client = Substitute.For<ISpotifyClient>();
        client.Search.Returns(search);
        client.Player.Returns(player);
        return client;
    }

    private static FullTrack MakeTrack(string name, string uri) =>
        new() { Name = name, Uri = uri, Artists = [new SimpleArtist { Name = "Artist" }] };

    private static TrackQueueService MakeQueueService(Queue<ISpotifyClient> clients, IChatGui chatGui) =>
        new(TestDoubles.SeamedPollingService(clients, chatGui), Substitute.For<IPluginLog>(), TestDoubles.ChatNotifier(chatGui));

    [Fact]
    public async Task HappyPath_SearchesAndQueuesTheMatch()
    {
        var client = MakeClient();
        var chatGui = Substitute.For<IChatGui>();

        await MakeQueueService(new Queue<ISpotifyClient>([client]), chatGui)
            .QueueTrackFromTitleAsync(new SongQuery("Song", ["Song"]));

        await client.Player.Received(1).AddToQueue(
            Arg.Is<PlayerAddToQueueRequest>(r => r.Uri == TrackUri), Arg.Any<CancellationToken>());
        chatGui.Received(1).Print(
            Arg.Is<string>(s => s.Contains("Queued \"Song\"")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task CallRejectedWith401_RefreshesOnceAndQueuesOnTheFreshClient(bool searchFails, bool queueFails)
    {
        var stale = MakeClient(searchFails, queueFails);
        var fresh = MakeClient();
        var chatGui = Substitute.For<IChatGui>();
        var polling = TestDoubles.SeamedPollingService(new Queue<ISpotifyClient>([stale, fresh]), chatGui);

        await new TrackQueueService(polling, Substitute.For<IPluginLog>(), TestDoubles.ChatNotifier(chatGui))
            .QueueTrackFromTitleAsync(new SongQuery("Song", ["Song"]));

        await fresh.Player.Received(1).AddToQueue(Arg.Any<PlayerAddToQueueRequest>(), Arg.Any<CancellationToken>());
        if (searchFails) await stale.Player.DidNotReceive().AddToQueue(Arg.Any<PlayerAddToQueueRequest>(), Arg.Any<CancellationToken>());
        polling.TokenRefreshCount.Should().Be(2);
        chatGui.DidNotReceive().PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public async Task PersistentlyUnauthorized_StillTellsTheUserToReauthenticate()
    {
        var chatGui = Substitute.For<IChatGui>();
        var clients = new Queue<ISpotifyClient>([MakeClient(queueFails: true), MakeClient(queueFails: true)]);

        await MakeQueueService(clients, chatGui).QueueTrackFromTitleAsync(new SongQuery("Song", ["Song"]));

        chatGui.Received(1).PrintError(
            Arg.Is<string>(s => s.Contains("queue permission")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public async Task WhileRateLimited_RefusesWithoutCallingSpotify()
    {
        var client = MakeClient();
        var chatGui = Substitute.For<IChatGui>();
        var polling = TestDoubles.SeamedPollingService(new Queue<ISpotifyClient>([client]), chatGui);
        polling.RateLimitGate.Activate(TimeSpan.FromMinutes(1), DateTime.UtcNow);

        await new TrackQueueService(polling, Substitute.For<IPluginLog>(), TestDoubles.ChatNotifier(chatGui))
            .QueueTrackFromTitleAsync(new SongQuery("Song", ["Song"]));

        await client.Search.DidNotReceive().Item(Arg.Any<SearchRequest>(), Arg.Any<CancellationToken>());
        chatGui.Received(1).PrintError(
            Arg.Is<string>(s => s.Contains("rate limiting")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Theory]
    [InlineData("refresh-token", "client-id", true)]
    [InlineData("", "client-id", false)]
    [InlineData("refresh-token", "", false)]
    public void CanQueue_OnlyWithASavedLogin(string refreshToken, string clientId, bool expected)
    {
        var config = new Config { SpotifyRefreshToken = refreshToken, SpotifyClientId = clientId };
        var polling = new SpotifyPollingService(config, Substitute.For<IPluginLog>(), TestDoubles.ChatNotifier());

        new TrackQueueService(polling, Substitute.For<IPluginLog>(), TestDoubles.ChatNotifier()).CanQueue.Should().Be(expected);
    }

    [Fact]
    public async Task NoSearchResults_TellsTheUserAndDoesNotQueue()
    {
        var client = MakeClient(results: []);
        var chatGui = Substitute.For<IChatGui>();

        await MakeQueueService(new Queue<ISpotifyClient>([client]), chatGui)
            .QueueTrackFromTitleAsync(new SongQuery("Nothing", ["Nothing"]));

        await client.Player.DidNotReceive().AddToQueue(Arg.Any<PlayerAddToQueueRequest>(), Arg.Any<CancellationToken>());
        chatGui.Received(1).Print(
            Arg.Is<string>(s => s.Contains("No track found for")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public async Task QueueNearbySong_NothingSeenYet_TellsTheUserWithoutCallingSpotify()
    {
        var client = MakeClient();
        var chatGui = Substitute.For<IChatGui>();

        MakeQueueService(new Queue<ISpotifyClient>([client]), chatGui).QueueNearbySong(null);

        await client.Search.DidNotReceive().Item(Arg.Any<SearchRequest>(), Arg.Any<CancellationToken>());
        chatGui.Received(1).Print(
            Arg.Is<string>(s => s.Contains("Haven't seen their song info yet")),
            Arg.Any<string?>(), Arg.Any<ushort?>());
    }
}

public class TrackQueueServiceTests
{
    [Theory]
    [InlineData("Usseewa|うっせぇわ", "うっせぇわ|Ado", "うっせぇわ")]
    [InlineData("Some Remix|FATE", "FATE - Alan Walker Ava Max", "FATE")]
    [InlineData("Top Hit|Second Hit", "completely different text", "Top Hit")]
    [InlineData("Other|The Phoenix", "the phoenix", "The Phoenix")]
    public void PickBestMatch_PrefersAnExactThenAContainedNameElseTheTopHit(string results, string hints, string expected)
    {
        var tracks = results.Split('|').Select(name => new FullTrack { Name = name }).ToArray();

        TrackQueueService.PickBestMatch(tracks, hints.Split('|')).Name.Should().Be(expected);
    }

}
