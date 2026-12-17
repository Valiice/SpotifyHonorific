using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;
using Dalamud.Plugin.Services;
using FluentAssertions;
using NSubstitute;
using SpotifyHonorific.Core;

namespace SpotifyHonorific.Tests;

public class NearbyTitleWatcherTests
{
    private const uint UnsetHomeWorld = 0;

    private static IPlayerCharacter MakePlayer(string name)
    {
        var player = Substitute.For<IPlayerCharacter>();
        player.Name.Returns(new SeString(new TextPayload(name)));
        return player;
    }

    private static IObjectTable MakeObjectTable(params IGameObject?[] nearby)
    {
        var objectTable = Substitute.For<IObjectTable>();
        objectTable.Length.Returns(nearby.Length + 1);
        objectTable[0].Returns((IGameObject?)null);
        for (var i = 0; i < nearby.Length; i++)
        {
            objectTable[i + 1].Returns(nearby[i]);
        }
        return objectTable;
    }

    private static IObjectTable MakeLargeObjectTable(int length)
    {
        var players = new IGameObject?[length - 1];
        for (var i = 0; i < players.Length; i++)
        {
            players[i] = MakePlayer($"Test Player {i + 1}");
        }
        return MakeObjectTable(players);
    }

    private static IHonorificTitleReader MakeReader(Func<string> title)
    {
        var titleReader = Substitute.For<IHonorificTitleReader>();
        titleReader.TryGetTitle(Arg.Any<int>(), Arg.Any<DateTime>(), out Arg.Any<string>())
            .Returns(x => { x[2] = title(); return true; });
        return titleReader;
    }

    [Fact]
    public void Update_BelowTickInterval_DoesNotPoll()
    {
        var objectTable = Substitute.For<IObjectTable>();
        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), objectTable, Substitute.For<IHonorificTitleReader>(), new RecentTitleCache());

        watcher.Update(1.0);

        _ = objectTable.DidNotReceive().Length;
    }

    [Fact]
    public void Update_AtTickInterval_PollsNearbyPlayersIntoHistory()
    {
        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeObjectTable(MakePlayer("Test Player")), MakeReader(() => "♪ Track - Artist ♪"), new RecentTitleCache());

        watcher.Update(3.0);

        watcher.History.Should().ContainSingle();
        watcher.History[0].CharacterName.Should().Be("Test Player");
        watcher.History[0].RawTitle.Should().Be("♪ Track - Artist ♪");
    }

    [Fact]
    public void Update_ReaderReturnsFalse_SkipsThatCharacter()
    {
        var titleReader = Substitute.For<IHonorificTitleReader>();
        titleReader.TryGetTitle(Arg.Any<int>(), Arg.Any<DateTime>(), out Arg.Any<string>()).Returns(false);

        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeObjectTable(MakePlayer("Test Player")), titleReader, new RecentTitleCache());
        watcher.Update(3.0);

        watcher.History.Should().BeEmpty();
    }

    [Fact]
    public void Update_NonPlayerObject_IsSkipped()
    {
        var titleReader = Substitute.For<IHonorificTitleReader>();

        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeObjectTable(Substitute.For<IGameObject>()), titleReader, new RecentTitleCache());
        watcher.Update(3.0);

        watcher.History.Should().BeEmpty();
        titleReader.DidNotReceive().TryGetTitle(Arg.Any<int>(), Arg.Any<DateTime>(), out Arg.Any<string>());
    }

    [Fact]
    public void Update_RealTitle_FeedsRecentTitleCacheWithCleanedText()
    {
        var recentTitleCache = new RecentTitleCache();
        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeObjectTable(MakePlayer("Test Player")), MakeReader(() => "♪ DECADANCE ♪"), recentTitleCache);

        watcher.Update(3.0);

        recentTitleCache.BuildSearchQuery(new NearbyPlayerId("Test Player", UnsetHomeWorld), DateTime.UtcNow, null)!.Text.Should().Be("DECADANCE");
    }

    [Fact]
    public void Update_PlaceholderTitle_DoesNotFeedRecentTitleCache()
    {
        var recentTitleCache = new RecentTitleCache();
        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeObjectTable(MakePlayer("Test Player")), MakeReader(() => "♪Listening to Spotify♪"), recentTitleCache);

        watcher.Update(3.0);

        var player = new NearbyPlayerId("Test Player", UnsetHomeWorld);
        recentTitleCache.BuildSearchQuery(player, DateTime.UtcNow, null).Should().BeNull();
        watcher.History.Should().ContainSingle(e => e.KnownSpotifyListener);
    }

    [Fact]
    public void Update_PlaceholderAfterSong_KeepsLastSongForAPlayerWhoLeaves()
    {
        var titles = new Queue<string>(["♪Heart of Stone♪", "♪Listening to Spotify♪"]);
        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeObjectTable(MakePlayer("Test Player")), MakeReader(titles.Dequeue), new RecentTitleCache());

        watcher.Update(3.0);
        watcher.Update(3.0);

        watcher.History[0].RawTitle.Should().Be("♪Listening to Spotify♪");
        watcher.History[0].LastSong.Should().Be("Heart of Stone");
    }

    [Fact]
    public void Update_LargeTable_ProcessesTwentyFiveSlotsPerFrame()
    {
        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeLargeObjectTable(60), MakeReader(() => "♪ Track - Artist ♪"), new RecentTitleCache());

        watcher.Update(3.0);
        watcher.History.Should().HaveCount(25);

        watcher.Update(0.016);
        watcher.History.Should().HaveCount(50);

        watcher.Update(0.016);
        watcher.History.Should().HaveCount(59);
    }

    [Fact]
    public void Update_TableLongerThanCharacterSlots_StopsAtSlot200()
    {
        var titleReader = MakeReader(() => "♪ Track - Artist ♪");
        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeLargeObjectTable(250), titleReader, new RecentTitleCache());

        watcher.Update(3.0);
        while (watcher.CompletedPasses == 0) watcher.Update(0.016);

        titleReader.Received(199).TryGetTitle(Arg.Any<int>(), Arg.Any<DateTime>(), out Arg.Any<string>());
        titleReader.DidNotReceive().TryGetTitle(Arg.Is<int>(i => i >= 200), Arg.Any<DateTime>(), out Arg.Any<string>());
    }

    [Fact]
    public void Update_DuringPass_DoesNotStartAnotherPass()
    {
        var titleReader = MakeReader(() => "♪ Track - Artist ♪");
        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeLargeObjectTable(60), titleReader, new RecentTitleCache());

        watcher.Update(3.0);
        watcher.Update(3.0);

        watcher.History.Should().HaveCount(50);
        titleReader.Received(50).TryGetTitle(Arg.Any<int>(), Arg.Any<DateTime>(), out Arg.Any<string>());
    }

    [Fact]
    public void Update_AfterPassCompletes_TimerStartsFromZero()
    {
        var titleReader = MakeReader(() => "♪ Track - Artist ♪");
        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeObjectTable(MakePlayer("Test Player")), titleReader, new RecentTitleCache());

        watcher.Update(3.0);
        titleReader.ClearReceivedCalls();

        watcher.Update(2.9);
        titleReader.DidNotReceive().TryGetTitle(Arg.Any<int>(), Arg.Any<DateTime>(), out Arg.Any<string>());

        watcher.Update(0.2);
        titleReader.Received(1).TryGetTitle(Arg.Any<int>(), Arg.Any<DateTime>(), out Arg.Any<string>());
    }

    [Fact]
    public void Scans_WhileTheOwnTitleIsActive_AndStopsWhenItGoesOff()
    {
        var framework = Substitute.For<IFramework>();
        var watcher = new NearbyTitleWatcher(framework, MakeObjectTable(), Substitute.For<IHonorificTitleReader>(), new RecentTitleCache());

        watcher.SetTitleActive(true);
        watcher.SetTitleActive(false);

        framework.Received(1).Update += Arg.Any<IFramework.OnUpdateDelegate>();
        framework.Received(1).Update -= Arg.Any<IFramework.OnUpdateDelegate>();
    }

    [Fact]
    public void Scans_WhileTheNearbyViewIsShown_EvenWithTheTitleOff()
    {
        var framework = Substitute.For<IFramework>();
        var watcher = new NearbyTitleWatcher(framework, MakeObjectTable(), Substitute.For<IHonorificTitleReader>(), new RecentTitleCache());

        watcher.KeepRunningWhileViewed();
        watcher.KeepRunningWhileViewed();
        watcher.Dispose();

        framework.Received(1).Update += Arg.Any<IFramework.OnUpdateDelegate>();
        framework.Received(1).Update -= Arg.Any<IFramework.OnUpdateDelegate>();
    }

    [Fact]
    public void Stopping_MidPass_StartsAFreshPassNextTime()
    {
        var titleReader = MakeReader(() => "♪ Track - Artist ♪");
        var watcher = new NearbyTitleWatcher(Substitute.For<IFramework>(), MakeLargeObjectTable(60), titleReader, new RecentTitleCache());
        watcher.SetTitleActive(true);
        watcher.Update(3.0);

        watcher.SetTitleActive(false);
        watcher.SetTitleActive(true);
        watcher.Update(3.0);

        titleReader.Received(2).TryGetTitle(1, Arg.Any<DateTime>(), out Arg.Any<string>());
        titleReader.DidNotReceive().TryGetTitle(26, Arg.Any<DateTime>(), out Arg.Any<string>());
    }

    [Fact]
    public void StopsScanning_OnceTheNearbyViewIsGoneForASecond()
    {
        var now = new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc);
        var framework = Substitute.For<IFramework>();
        var watcher = new NearbyTitleWatcher(framework, MakeObjectTable(), Substitute.For<IHonorificTitleReader>(), new RecentTitleCache()) { UtcNow = () => now };

        watcher.KeepRunningWhileViewed();
        framework.Update += Raise.Event<IFramework.OnUpdateDelegate>(framework);
        framework.DidNotReceive().Update -= Arg.Any<IFramework.OnUpdateDelegate>();

        now = now.AddSeconds(1.5);
        framework.Update += Raise.Event<IFramework.OnUpdateDelegate>(framework);
        framework.Received(1).Update -= Arg.Any<IFramework.OnUpdateDelegate>();
    }
}
