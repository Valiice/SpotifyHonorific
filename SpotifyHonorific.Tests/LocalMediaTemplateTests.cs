using FluentAssertions;
using Scriban;
using SpotifyAPI.Web;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Updaters;

namespace SpotifyHonorific.Tests;

public class LocalMediaTemplateTests
{
    public static TheoryData<string> TrackExpressions =>
    [
        "Activity.Name", "Activity.Artists[0].Name", "Activity.Artists | array.map \"Name\" | array.join \", \"",
        "Activity.Album.Name", "Activity.DurationMs", "Activity.ProgressMs", "Context.SecsElapsed",
        "Activity.Album.Images[0].Url", "Activity.Album.ReleaseDate | string.slice 0 4", "Activity.Album.Artists[0].Name",
        "Activity.Album.TotalTracks", "Activity.Album.AlbumType", "Activity.Popularity", "Activity.Explicit", "Activity.Id",
        "Activity.Uri", "Activity.ExternalUrls.spotify", "Activity.Album.ExternalUrls.spotify", "Activity.TrackNumber",
        "Activity.DiscNumber", "Activity.IsLocal", "Activity.Artists[0].Id", "Activity.Artists[0].ExternalUrls.spotify",
        "Activity.PreviewUrl", "Activity.Name | string.upcase", "Activity.Album.Name | string.size",
    ];

    [Theory]
    [MemberData(nameof(TrackExpressions))]
    public void OfflineSpotifyTrack_RendersEveryTrackMember(string expression)
    {
        var track = new MediaTrack("Spotify.exe", "Never Gonna Give You Up", ["Rick Astley"], "Whenever You Need Somebody",
            TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(3.5), DateTimeOffset.Now, AlbumArtists: ["Rick Astley"], TrackNumber: 1);

        var render = () => Render(expression, LocalMediaSource.ToTrack(track));

        render.Should().NotThrow();
    }

    [Theory]
    [MemberData(nameof(TrackExpressions))]
    public void BrowserVideoWithoutAlbumOrTimeline_RendersEveryTrackMember(string expression)
    {
        var track = new MediaTrack("Chrome", "Me at the zoo", ["jawed"], "", TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.FromFileTime(0));

        var render = () => Render(expression, LocalMediaSource.ToTrack(track));

        render.Should().NotThrow();
    }

    [Theory]
    [MemberData(nameof(TrackExpressions))]
    public void OfflineSpotifyLocalFileWithoutTags_RendersEveryTrackMember(string expression)
    {
        var track = new MediaTrack("Spotify.exe", "my_recording", [], "", TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(2), DateTimeOffset.Now);

        var render = () => Render(expression, LocalMediaSource.ToTrack(track));

        render.Should().NotThrow();
    }

    [Theory]
    [MemberData(nameof(TrackExpressions))]
    public void AccountModeLocalFileWithoutTags_RendersEveryTrackMember(string expression)
    {
        var render = () => Render(expression, ApiLocalFile());

        render.Should().NotThrow();
    }

    // Shape of a local file in the Web API: no ids, no links, no cover, empty album.
    private static FullTrack ApiLocalFile() => new()
    {
        Name = "my_recording",
        Uri = "spotify:local:::my_recording:120",
        IsLocal = true,
        DurationMs = 120000,
        Artists = [],
        Album = new SimpleAlbum { Name = "", Artists = [], Images = [] },
    };

    [Theory]
    [InlineData(0, "♪Listening to Spotify♪", "♪my_recording♪")]
    [InlineData(15, "♪my_recording♪", "♪my_recording♪")]
    [InlineData(25, "♪♪", "♪my_recording♪")]
    public void DefaultTemplates_RenderASongWithoutTags(int secondsElapsed, string spotify, string simple)
    {
        var context = new UpdaterContext { SecsElapsed = secondsElapsed };
        var activity = TitleRenderingService.CreateActivity(ApiLocalFile(), context);

        var titles = ActivityConfig.GetDefaults().Select(c => TitleRenderingService.Render(Template.Parse(c.TitleTemplate), activity, context).Trim());

        titles.Should().Equal(spotify, simple);
    }

    [Theory]
    [InlineData("{{ Activity.Nmae }}")]
    [InlineData("{{ Activity.Album.Artists[3].Name }}")]
    [InlineData("{{ Activity.Album.Images[0].Url }}")]
    public void Render_LeavesMissingValuesEmpty(string template)
    {
        var context = new UpdaterContext();
        var activity = TitleRenderingService.CreateActivity(ApiLocalFile(), context);

        TitleRenderingService.Render(Template.Parse(template), activity, context).Should().BeEmpty();
    }

    [Fact]
    public void AlbumArtist_FallsBackToTrackArtists()
    {
        var full = LocalMediaSource.ToTrack(new MediaTrack("Chrome", "Title", ["A", "B"], "Album", TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.Now));

        full.Album.Artists.Select(a => a.Name).Should().Equal("A", "B");
    }

    private static string Render(string expression, FullTrack track)
    {
        var context = new UpdaterContext { SecsElapsed = 12, TrackStartedAt = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(30) };
        var activity = TitleRenderingService.CreateActivity(track, context);
        return TitleRenderingService.Render(Template.Parse("{{ " + expression + " }}"), activity, context);
    }
}
