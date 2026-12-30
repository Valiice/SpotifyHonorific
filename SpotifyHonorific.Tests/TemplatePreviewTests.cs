using FluentAssertions;
using SpotifyAPI.Web;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Windows;

namespace SpotifyHonorific.Tests;

public class TemplatePreviewTests
{
    private const string TimesOut = "{{ Activity.ProgressMs }}{{ \"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa!\" | regex.match \"^(a+)+$\" }}";

    private sealed class CountedTrack : FullTrack
    {
        private int _renders;

        // Scriban reads every property once per preview render.
        public int Renders => ++_renders;
    }

    private static CountedTrack Playing(string id) => new() { Id = id, Name = "Song", DurationMs = 200_000 };

    private static int RendersOf(CountedTrack track) => track.Renders - 1;

    private readonly TemplatePreview _preview = new();

    private void Refresh(string template, FullTrack track, double now)
        => _preview.Refresh(new ActivityConfig { TitleTemplate = template }, new PlaybackState { CurrentTrack = track, TrackStartedAt = DateTimeOffset.UtcNow }, false, now);

    [Fact]
    public void SlowTemplate_IsNotRenderedAgainForTheSameSong()
    {
        var firstPoll = Playing("track1");
        var secondPoll = Playing("track1");

        Refresh(TimesOut, firstPoll, 1);
        Refresh(TimesOut, firstPoll, 2);
        Refresh(TimesOut, secondPoll, 3);

        RendersOf(firstPoll).Should().Be(1);
        RendersOf(secondPoll).Should().Be(0);
    }

    [Fact]
    public void SlowTemplate_IsRenderedAgainForTheNextSongOrAnEdit()
    {
        var nextSong = Playing("track2");
        Refresh(TimesOut, Playing("track1"), 1);

        Refresh(TimesOut, nextSong, 2);
        Refresh("{{ Activity.Name }}", nextSong, 3);

        RendersOf(nextSong).Should().Be(2);
    }
}
