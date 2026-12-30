using SpotifyAPI.Web;
using Dalamud.Plugin.Services;
using FluentAssertions;
using Newtonsoft.Json.Linq;
using NSubstitute;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Gradient;
using SpotifyHonorific.Updaters;
using System.Numerics;

namespace SpotifyHonorific.Tests;

public class TitleRenderingServiceTests
{
    private readonly IChatGui _chatGui = Substitute.For<IChatGui>();
    private readonly TitleRenderingService _service;

    public TitleRenderingServiceTests()
    {
        _service = new TitleRenderingService(Substitute.For<IPluginLog>(), _chatGui);
    }

    private static FullTrack MakeTrack(string name = "Song", string artist = "Artist") => new()
    {
        Id = "track1",
        Name = name,
        DurationMs = 213_000,
        Artists = [new SimpleArtist { Name = artist }],
        Album = new SimpleAlbum { Name = "Album" },
    };

    private static UpdaterContext StartedAgo(double seconds)
        => new() { TrackStartedAt = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(seconds) };

    private string? Render(string template, FullTrack track, UpdaterContext context)
        => _service.RenderTitle(new ActivityConfig { TitleTemplate = template }, track, context);

    private const string ArtistSong = "{{ Activity.Artists[0].Name }} - {{ Activity.Name }}";

    [Fact]
    public void SerializeTitleData_NoGradient_IncludesGlowAndNoGradientKeys()
    {
        var config = new ActivityConfig
        {
            IsPrefix = false,
            Glow = new Vector3(1f, 0f, 1f)
        };
        var json = _service.SerializeTitleData("Test", config, true);
        var obj = JObject.Parse(json);
        obj.ContainsKey("Glow").Should().BeTrue();
        obj.ContainsKey("GradientColourSet").Should().BeFalse();
        obj.ContainsKey("GradientAnimationStyle").Should().BeFalse();
    }

    [Fact]
    public void SerializeTitleData_PresetGradient_IncludesGradientKeysAndOmitsGlow()
    {
        var config = new ActivityConfig
        {
            IsPrefix = false,
            GradientColourSet = 3,
            GradientAnimationStyle = GradientAnimationStyle.Wave,
        };
        var json = _service.SerializeTitleData("Test", config, true);
        var obj = JObject.Parse(json);
        obj["GradientColourSet"]!.Value<int>().Should().Be(3);
        obj["GradientAnimationStyle"]!.Value<int>().Should().Be((int)GradientAnimationStyle.Wave);
        obj.ContainsKey("Glow").Should().BeFalse();
        obj.ContainsKey("Color3").Should().BeFalse();
    }

    [Fact]
    public void SerializeTitleData_TwoColorGradient_IncludesGlowAndColor3()
    {
        var color1 = new Vector3(0.8f, 0.35f, 0.82f);
        var color2 = new Vector3(1f, 0.84f, 0f);
        var config = new ActivityConfig
        {
            IsPrefix = false,
            GradientColourSet = -1,
            Glow = color1,
            Color3 = color2,
            GradientAnimationStyle = GradientAnimationStyle.Pulse,
        };
        var json = _service.SerializeTitleData("Test", config, true);
        var obj = JObject.Parse(json);
        obj["GradientColourSet"]!.Value<int>().Should().Be(-1);
        obj["GradientAnimationStyle"]!.Value<int>().Should().Be((int)GradientAnimationStyle.Pulse);
        obj.ContainsKey("Glow").Should().BeTrue();
        obj.ContainsKey("Color3").Should().BeTrue();
    }

    [Fact]
    public void SerializeTitleData_AlwaysIncludesTitleAndIsPrefix()
    {
        var config = new ActivityConfig { IsPrefix = true };
        var json = _service.SerializeTitleData("My Title", config, true);
        var obj = JObject.Parse(json);
        obj["Title"]!.Value<string>().Should().Be("My Title");
        obj["IsPrefix"]!.Value<bool>().Should().BeTrue();
    }
    [Fact]
    public void RenderTitle_LongerThanLimit_IsTruncatedToLimitInsteadOfDropped()
    {
        var track = MakeTrack("A Song Title That Overflows", "Some Fairly Long Artist Name");

        var title = Render(ArtistSong, track, StartedAgo(1));

        title.Should().Be("Some Fairly Long Artist Name - A");
        title!.Length.Should().Be(32);
    }

    [Fact]
    public void RenderTitle_CutLandingOnSpace_DropsTrailingWhitespace()
    {
        var track = MakeTrack("Overflowing Song", "Some Fairly Long Artist Names");

        var title = Render(ArtistSong, track, StartedAgo(1));

        title.Should().Be("Some Fairly Long Artist Names -");
    }

    [Fact]
    public void RenderTitle_WithinLimit_IsUnchanged()
    {
        var track = MakeTrack();

        var title = Render(ArtistSong, track, StartedAgo(1));

        title.Should().Be("Artist - Song");
    }

    [Fact]
    public void RenderTitle_Overflow_WarnsInChatOncePerSession()
    {
        var first = MakeTrack("A Song Title That Overflows", "Some Fairly Long Artist Name");
        var second = MakeTrack("Another Overflowing Song", "Another Fairly Long Artist Name");

        Render(ArtistSong, first, StartedAgo(1));
        Render(ArtistSong, second, StartedAgo(1));

        _chatGui.Received(1).Print(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
        _chatGui.DidNotReceive().PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }
    [Fact]
    public void RenderTitle_ProgressMs_IsTimeSinceTrackStarted()
    {
        var track = MakeTrack();

        var title = Render("{{ Activity.ProgressMs // 1000 }}", track, StartedAgo(83.01));

        title.Should().Be("83");
    }

    [Fact]
    public void RenderTitle_ProgressMsPastEndOfTrack_IsDurationMs()
    {
        var track = MakeTrack();
        var context = new UpdaterContext { TrackStartedAt = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(300) };

        var title = Render("{{ Activity.ProgressMs }}", track, context);

        title.Should().Be("213000");
    }

    [Fact]
    public void RenderTitle_ProgressMsBeforeStartOfTrack_IsZero()
    {
        var track = MakeTrack();
        var context = new UpdaterContext { TrackStartedAt = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(300) };

        var title = Render("{{ Activity.ProgressMs }}", track, context);

        title.Should().Be("0");
    }

    [Fact]
    public void CreateActivity_MockTrackWithoutStartTime_HasZeroProgressMs()
    {
        var track = new { DurationMs = 213_000 };

        var activity = TitleRenderingService.CreateActivity(track, new UpdaterContext());

        activity["ProgressMs"].Should().Be(0);
    }
    [Fact]
    public void ExistingActivityMembers_StillRender()
    {
        var title = Render(
            "{{ Activity.Name }}|{{ Activity.Artists[0].Name }}|{{ Activity.Album.Name }}|{{ Activity.DurationMs }}",
            MakeTrack(), StartedAgo(5));

        title.Should().Be("Song|Artist|Album|213000");
    }

    [Fact]
    public void ReadmeClockExample_PadsSeconds()
    {
        var title = Render("{{ Activity.ProgressMs // 60000 }}:{{ Activity.ProgressMs // 1000 % 60 | math.format \"00\" }}", MakeTrack(), StartedAgo(65.01));

        title.Should().Be("1:05");
    }

    [Fact]
    public void SameTrack_KeepsAdvancingProgressBetweenRenders()
    {
        var track = MakeTrack();
        var context = StartedAgo(5.01);

        var first = int.Parse(Render("{{ Activity.ProgressMs // 1000 }}", track, context)!);
        context.TrackStartedAt -= TimeSpan.FromSeconds(10);
        var second = int.Parse(Render("{{ Activity.ProgressMs // 1000 }}", track, context)!);

        second.Should().Be(first + 10);
    }

    [Fact]
    public void NewTrack_RendersItsOwnMembers()
    {
        Render("{{ Activity.Name }}", MakeTrack("First"), StartedAgo(1));

        Render("{{ Activity.Name }}", MakeTrack("Second"), StartedAgo(1)).Should().Be("Second");
    }

    [Fact]
    public void BrokenTemplate_PrintsItsErrorOnce()
    {
        var track = MakeTrack();

        for (var i = 0; i < 5; i++)
        {
            Render("{{ if }}", track, StartedAgo(1)).Should().BeNull();
        }

        _chatGui.Received(1).PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void RuntimeTemplateError_PrintsOnceAndRendersNothing()
    {
        var track = MakeTrack();

        for (var i = 0; i < 3; i++)
        {
            Render("{{ Activity.Name | string.truncate }}", track, StartedAgo(1)).Should().BeNull();
        }

        _chatGui.Received(1).PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void SameTypoAfterAFix_IsReportedAgain()
    {
        var track = MakeTrack();

        Render("{{ if }}", track, StartedAgo(1));
        Render("{{ Activity.Name }}", track, StartedAgo(1));
        Render("{{ if }}", track, StartedAgo(1));

        _chatGui.Received(2).PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }

    [Fact]
    public void TemplateAssignments_DoNotCarryIntoTheNextRender()
    {
        var track = MakeTrack();
        const string template = "{{ Activity.Name = Activity.Name + \"!\" }}{{ Activity.Name }}";

        Render(template, track, StartedAgo(1));

        Render(template, track, StartedAgo(1)).Should().Be("Song!");
    }

    [Fact]
    public void TemplateVariables_DoNotCarryIntoTheNextRender()
    {
        const string template = "{{ if seen }}leaked{{ else }}fresh{{ end }}{{ seen = true }}";

        Render(template, MakeTrack(), StartedAgo(1));

        Render(template, MakeTrack(), StartedAgo(1)).Should().Be("fresh");
    }

    [Fact]
    public void FailedRender_LeavesNoPartialOutputForTheNextOne()
    {
        Render("partial{{ Activity.Name | string.truncate }}", MakeTrack(), StartedAgo(1)).Should().BeNull();

        Render("{{ Activity.Name }}", MakeTrack(), StartedAgo(1)).Should().Be("Song");
    }

    [Theory]
    [InlineData("{{ \"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa!\" | regex.match \"^(a+)+$\" }}")]
    [InlineData("{{ for i in 1..1000 }}{{ \"aaaaaaaaaaaaaaaaa!\" | regex.match \"^(a+)+$\" }}{{ end }}")]
    public void SlowRegexTemplate_IsStoppedQuickly(string template)
    {
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        Render(template, MakeTrack(), StartedAgo(1)).Should().BeNull();

        stopwatch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
    }

    private static readonly UpdaterContext SongStart = new() { SecsElapsed = 0 };
    private static readonly UpdaterContext LaterInTheSong = new() { SecsElapsed = 10 };

    private static string FailsAtSongStart(string failure) => "{{ if Context.SecsElapsed < 5 }}" + failure + "{{ end }}ok";

    private static readonly string TimesOutAtSongStart = FailsAtSongStart("{{ \"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa!\" | regex.match \"^(a+)+$\" }}");

    [Theory]
    [InlineData("{{ \"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa!\" | regex.match \"^(a+)+$\" }}")]
    [InlineData("{{ for i in 1..1000 }}{{ \"aaaaaaaaaaaaaaaaa!\" | regex.match \"^(a+)+$\" }}{{ end }}")]
    [InlineData("{{ 7 << 1000000 }}")]
    public void SlowFailure_IsNotRenderedAgainForTheSameSong(string failure)
    {
        var template = FailsAtSongStart(failure);

        Render(template, MakeTrack(), SongStart).Should().BeNull();

        Render(template, MakeTrack(), LaterInTheSong).Should().BeNull();
    }

    [Fact]
    public void SlowFailure_EndsWithTheNextSong()
    {
        var nextSong = MakeTrack();
        nextSong.Id = "track2";
        Render(TimesOutAtSongStart, MakeTrack(), SongStart).Should().BeNull();

        Render(TimesOutAtSongStart, nextSong, LaterInTheSong).Should().Be("ok");
        Render(TimesOutAtSongStart, MakeTrack(), LaterInTheSong).Should().Be("ok");
    }

    [Fact]
    public void SlowFailure_EndsWithATemplateEdit()
    {
        Render(TimesOutAtSongStart, MakeTrack(), SongStart).Should().BeNull();

        Render("{{ Activity.Name }}", MakeTrack(), SongStart).Should().Be("Song");
        Render(TimesOutAtSongStart, MakeTrack(), LaterInTheSong).Should().Be("ok");
    }

    [Theory]
    [InlineData(100, false)]
    [InlineData(250, true)]
    public void OrdinaryTemplateError_IsSlowOnlyPastTheRenderDeadline(int elapsedMs, bool expected)
    {
        TitleRenderingService.IsSlowFailure(new InvalidOperationException(), TimeSpan.FromMilliseconds(elapsedMs)).Should().Be(expected);
    }

    [Fact]
    public void Truncation_NeverSplitsAnEmoji()
    {
        var title = Render(new string('a', 31) + "🎵", MakeTrack(), StartedAgo(1));

        title.Should().Be(new string('a', 31));
    }
}

public class TitleRenderingServiceSuffixStrippingTests
{
    private const string TEMPLATE = """
        {{-
        title = Activity.Name | regex.replace " +[-(].*$" ""
        artist = Activity.Artists[0].Name
        full_string = title + " - " + artist

        output_string = full_string
        if (full_string | string.size) > 30
          output_string = (Context.SecsElapsed % 15) < 10 ? title : artist
        end
        -}}
        ♪{{ output_string | string.truncate 30 }}♪
        """;

    private readonly TitleRenderingService _service = new(Substitute.For<IPluginLog>(), Substitute.For<IChatGui>());

    [Theory]
    [InlineData("(Don't Fear) The Reaper", "Blue Öyster Cult", 0, "♪(Don't Fear) The Reaper♪")]
    [InlineData("(Don't Fear) The Reaper", "Blue Öyster Cult", 12, "♪Blue Öyster Cult♪")]
    [InlineData("Hello (feat. Someone)", "Adele", 0, "♪Hello - Adele♪")]
    [InlineData("Sexy Bitch (feat. Akon)", "David Guetta", 0, "♪Sexy Bitch - David Guetta♪")]
    [InlineData("Hello - 2011 Remaster", "Adele", 0, "♪Hello - Adele♪")]
    [InlineData("Anti-Hero", "Taylor Swift", 0, "♪Anti-Hero - Taylor Swift♪")]
    public void RenderTitle_StripsOnlyTrailingSuffixes(string name, string artist, double secsElapsed, string expected)
    {
        var track = new FullTrack { Id = "track1", Name = name, Artists = [new SimpleArtist { Name = artist }] };
        var config = new ActivityConfig { TitleTemplate = TEMPLATE };

        var title = _service.RenderTitle(config, track, new UpdaterContext { SecsElapsed = secsElapsed });

        title.Should().Be(expected);
    }
}
