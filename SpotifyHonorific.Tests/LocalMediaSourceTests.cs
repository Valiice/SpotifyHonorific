using FluentAssertions;
using NSubstitute;
using SpotifyHonorific.Core;

namespace SpotifyHonorific.Tests;

public class LocalMediaSourceTests
{
    private const bool Playing = true;
    private const bool Paused = false;
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 5, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Candidates_SpotifyOnly_IgnoresOtherPlayers()
    {
        var sessions = new[] { new MediaSession("Chrome", Playing), new MediaSession("Spotify.exe", Paused) };

        LocalMediaSource.Candidates(sessions, anyPlayer: false).Should().BeEmpty();
    }

    [Fact]
    public void Candidates_MatchesRenamedSpotifyClients()
    {
        var sessions = new[] { new MediaSession("spotifast.exe", Playing) };

        LocalMediaSource.Candidates(sessions, anyPlayer: false).Should().Equal(0);
    }

    [Fact]
    public void Candidates_AnyPlayer_PutsSpotifyFirst()
    {
        var sessions = new[] { new MediaSession("Chrome", Playing), new MediaSession("Spotify.exe", Playing) };

        LocalMediaSource.Candidates(sessions, anyPlayer: true).Should().Equal(1, 0);
    }

    [Fact]
    public void Candidates_SkipsPausedPlayers()
    {
        var sessions = new[] { new MediaSession("Spotify.exe", Paused), new MediaSession("Chrome", Playing) };

        LocalMediaSource.Candidates(sessions, anyPlayer: true).Should().Equal(1);
    }

    [Fact]
    public void IsAcceptable_MusicOnly_SkipsBrowserVideosWithoutAlbum()
    {
        var video = Track(appId: "Chrome", album: "");

        LocalMediaSource.IsAcceptable(video, musicOnly: true).Should().BeFalse();
        LocalMediaSource.IsAcceptable(video, musicOnly: false).Should().BeTrue();
    }

    [Fact]
    public void IsAcceptable_MusicOnly_KeepsTracksWithAlbumAndSpotify()
    {
        LocalMediaSource.IsAcceptable(Track(appId: "Chrome", album: "One More Time"), musicOnly: true).Should().BeTrue();
        LocalMediaSource.IsAcceptable(Track(appId: "Spotify.exe", album: ""), musicOnly: true).Should().BeTrue();
    }

    [Fact]
    public void IsAcceptable_RejectsEmptyTitle()
    {
        LocalMediaSource.IsAcceptable(Track(title: " "), musicOnly: false).Should().BeFalse();
    }

    [Fact]
    public void ProgressMs_CountsForwardFromLastUpdate()
    {
        var track = Track(position: TimeSpan.FromSeconds(10), end: TimeSpan.FromMinutes(3), lastUpdated: Now.AddSeconds(-5));

        LocalMediaSource.ProgressMs(track, Now).Should().Be(15_000);
    }

    [Fact]
    public void ProgressMs_StopsAtTrackEnd()
    {
        var track = Track(position: TimeSpan.FromSeconds(170), end: TimeSpan.FromSeconds(175), lastUpdated: Now.AddSeconds(-60));

        LocalMediaSource.ProgressMs(track, Now).Should().Be(175_000);
    }

    [Fact]
    public void ProgressMs_IsNeverNegativeWhenTheClockIsBehind()
    {
        var track = Track(position: TimeSpan.Zero, lastUpdated: Now.AddSeconds(30));

        LocalMediaSource.ProgressMs(track, Now).Should().Be(0);
    }

    [Fact]
    public void Candidates_NoSessions_IsEmpty()
    {
        LocalMediaSource.Candidates([], anyPlayer: true).Should().BeEmpty();
    }

    [Fact]
    public void ProgressMs_IsZeroWithoutTimeline()
    {
        var stream = Track(end: TimeSpan.Zero, lastUpdated: DateTimeOffset.FromFileTime(0));

        LocalMediaSource.ProgressMs(stream, Now).Should().Be(0);
    }

    [Fact]
    public void ToTrack_KeepsEveryArtistAndBuildsStableId()
    {
        var track = Track(artists: ["Aiobahn +81", "DEMONDICE"]);

        var full = LocalMediaSource.ToTrack(track);

        full.Artists.Select(a => a.Name).Should().Equal("Aiobahn +81", "DEMONDICE");
        full.Id.Should().Be(LocalMediaSource.ToTrack(track).Id);
        full.Album.Images.Should().ContainSingle().Which.Url.Should().BeEmpty();
    }

    [Fact]
    public void ToTrack_IdChangesWhenTheLengthArrivesLate()
    {
        var withoutLength = LocalMediaSource.ToTrack(Track(end: TimeSpan.Zero));
        var withLength = LocalMediaSource.ToTrack(Track());

        withLength.Id.Should().NotBe(withoutLength.Id);
    }

    [Fact]
    public async Task TwoSpotifyPlayers_KeepReadingTheSameOne()
    {
        var reader = Substitute.For<IMediaReader>();
        var source = new LocalMediaSource(reader);
        IReadOnlyList<MediaSession> sessions = [new("Spotify.exe", Playing), new("spotifast.exe", Playing)];
        reader.ReadAsync(default!, default!).ReturnsForAnyArgs(ci =>
        {
            var first = ci.Arg<Func<IReadOnlyList<MediaSession>, IEnumerable<int>>>()(sessions).First();
            return Task.FromResult<MediaReadResult?>(new MediaReadResult(sessions, Track(appId: sessions[first].AppId, title: sessions[first].AppId)));
        });

        await source.GetCurrentlyPlayingTrackAsync(anyPlayer: false, musicOnly: false);
        sessions = [sessions[1], sessions[0]];
        var second = await source.GetCurrentlyPlayingTrackAsync(anyPlayer: false, musicOnly: false);

        second!.Track!.Name.Should().Be("Spotify.exe");
    }

    [Fact]
    public async Task UnreadablePlayers_AreAFailedPollButNoTrackIsAStop()
    {
        var reader = Substitute.For<IMediaReader>();
        var source = new LocalMediaSource(reader);

        reader.ReadAsync(default!, default!).ReturnsForAnyArgs(Task.FromResult<MediaReadResult?>(null));
        (await source.GetCurrentlyPlayingTrackAsync(anyPlayer: false, musicOnly: false)).Should().BeNull();

        reader.ReadAsync(default!, default!).ReturnsForAnyArgs(Task.FromResult<MediaReadResult?>(new MediaReadResult([], null)));
        var stopped = await source.GetCurrentlyPlayingTrackAsync(anyPlayer: false, musicOnly: false);
        stopped.Should().NotBeNull();
        stopped!.Track.Should().BeNull();
    }

    private static MediaTrack Track(
        string appId = "Spotify.exe",
        string title = "Title",
        IReadOnlyList<string>? artists = null,
        string album = "Album",
        TimeSpan? position = null,
        TimeSpan? end = null,
        DateTimeOffset? lastUpdated = null)
        => new(appId, title, artists ?? ["Artist"], album, position ?? TimeSpan.Zero, end ?? TimeSpan.FromMinutes(3), lastUpdated ?? Now);

    [Fact]
    public void NoReader_OnLinux_AsksForGdbus()
        => LocalMediaSource.NoReaderText(linuxHost: true).Should().Contain("gdbus");

    [Fact]
    public void NoReader_ElsewhereUnderWine_SaysWhichSystemsWork()
        => LocalMediaSource.NoReaderText(linuxHost: false).Should().Be("Offline mode and Any player only work on Windows and Linux.");

    [Fact]
    public void WindowsArtistString_IsSplitOnCommas()
        => WindowsMediaInterop.SplitArtists("Aiobahn +81, DEMONDICE").Should().Equal("Aiobahn +81", "DEMONDICE");
}
