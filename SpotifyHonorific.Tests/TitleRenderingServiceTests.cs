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
    private readonly TitleRenderingService _service;

    public TitleRenderingServiceTests()
    {
        var cache = new TemplateCache(Substitute.For<IPluginLog>());
        _service = new TitleRenderingService(cache, Substitute.For<IPluginLog>(), Substitute.For<IChatGui>());
    }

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
}

public class TitleRenderingServiceOverflowTests
{
    private readonly IChatGui _chatGui = Substitute.For<IChatGui>();
    private readonly TitleRenderingService _service;

    public TitleRenderingServiceOverflowTests()
    {
        var cache = new TemplateCache(Substitute.For<IPluginLog>());
        _service = new TitleRenderingService(cache, Substitute.For<IPluginLog>(), _chatGui);
    }

    private static UpdaterContext MakeContext() => new() { SecsElapsed = 0 };

    private static ActivityConfig ArtistSongTemplate() => new()
    {
        TitleTemplate = "{{ Activity.Artists[0].Name }} - {{ Activity.Name }}",
    };

    private static FullTrack MakeTrack(string artist, string name) => new()
    {
        Id = "track1",
        Name = name,
        Artists = [new SimpleArtist { Name = artist }],
    };

    [Fact]
    public void RenderTitle_LongerThanLimit_IsTruncatedToLimitInsteadOfDropped()
    {
        var track = MakeTrack("Some Fairly Long Artist Name", "A Song Title That Overflows");

        var title = _service.RenderTitle(ArtistSongTemplate(), track, MakeContext());

        title.Should().Be("Some Fairly Long Artist Name - A");
        title!.Length.Should().Be(32);
    }

    [Fact]
    public void RenderTitle_CutLandingOnSpace_DropsTrailingWhitespace()
    {
        var track = MakeTrack("Some Fairly Long Artist Names", "Overflowing Song");

        var title = _service.RenderTitle(ArtistSongTemplate(), track, MakeContext());

        title.Should().Be("Some Fairly Long Artist Names -");
    }

    [Fact]
    public void RenderTitle_WithinLimit_IsUnchanged()
    {
        var track = MakeTrack("Artist", "Song");

        var title = _service.RenderTitle(ArtistSongTemplate(), track, MakeContext());

        title.Should().Be("Artist - Song");
    }

    [Fact]
    public void RenderTitle_Overflow_WarnsInChatOncePerSession()
    {
        var first = MakeTrack("Some Fairly Long Artist Name", "A Song Title That Overflows");
        var second = MakeTrack("Another Fairly Long Artist Name", "Another Overflowing Song");

        _service.RenderTitle(ArtistSongTemplate(), first, MakeContext());
        _service.RenderTitle(ArtistSongTemplate(), second, MakeContext());

        _chatGui.Received(1).Print(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
        _chatGui.DidNotReceive().PrintError(Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<ushort?>());
    }
}

public class TitleRenderingServiceProgressMsTests
{
    private readonly TitleRenderingService _service;

    public TitleRenderingServiceProgressMsTests()
    {
        var cache = new TemplateCache(Substitute.For<IPluginLog>());
        _service = new TitleRenderingService(cache, Substitute.For<IPluginLog>(), Substitute.For<IChatGui>());
    }

    private static FullTrack MakeTrack(string artist, string name) => new()
    {
        Id = "track1",
        Name = name,
        Artists = [new SimpleArtist { Name = artist }],
        DurationMs = 213_000,
    };

    private static ActivityConfig ProgressMsTemplate() => new() { TitleTemplate = "{{ Activity.ProgressMs }}" };

    [Fact]
    public void RenderTitle_ProgressMs_IsTimeSinceTrackStarted()
    {
        var track = MakeTrack("Artist", "Song");
        var config = new ActivityConfig { TitleTemplate = "{{ Activity.ProgressMs // 1000 }}" };
        var context = new UpdaterContext { TrackStartedAt = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(83.5) };

        var title = _service.RenderTitle(config, track, context);

        title.Should().Be("83");
    }

    [Fact]
    public void RenderTitle_ProgressMsPastEndOfTrack_IsDurationMs()
    {
        var track = MakeTrack("Artist", "Song");
        var context = new UpdaterContext { TrackStartedAt = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(300) };

        var title = _service.RenderTitle(ProgressMsTemplate(), track, context);

        title.Should().Be("213000");
    }

    [Fact]
    public void RenderTitle_ProgressMsBeforeStartOfTrack_IsZero()
    {
        var track = MakeTrack("Artist", "Song");
        var context = new UpdaterContext { TrackStartedAt = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(300) };

        var title = _service.RenderTitle(ProgressMsTemplate(), track, context);

        title.Should().Be("0");
    }

    [Fact]
    public void CreateActivity_MockTrackWithoutStartTime_HasZeroProgressMs()
    {
        var track = new { DurationMs = 213_000 };

        var activity = TitleRenderingService.CreateActivity(track, new UpdaterContext());

        activity["ProgressMs"].Should().Be(0);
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

    private readonly TitleRenderingService _service = new(
        new TemplateCache(Substitute.For<IPluginLog>()), Substitute.For<IPluginLog>(), Substitute.For<IChatGui>());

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

public class TitleRenderingServiceRenderReuseTests
{
    private readonly IChatGui _chatGui = Substitute.For<IChatGui>();
    private readonly TitleRenderingService _service;

    public TitleRenderingServiceRenderReuseTests()
    {
        _service = new TitleRenderingService(new TemplateCache(Substitute.For<IPluginLog>()), Substitute.For<IPluginLog>(), _chatGui);
    }

    private static FullTrack MakeTrack(string name = "Song") => new()
    {
        Id = "track1",
        Name = name,
        DurationMs = 210_000,
        Artists = [new SimpleArtist { Name = "Artist" }],
        Album = new SimpleAlbum { Name = "Album" },
    };

    private static UpdaterContext StartedAgo(double seconds)
        => new() { TrackStartedAt = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(seconds) };

    private string? Render(string template, FullTrack track, UpdaterContext context)
        => _service.RenderTitle(new ActivityConfig { TitleTemplate = template }, track, context);

    [Fact]
    public void ExistingActivityMembers_StillRender()
    {
        var title = Render(
            "{{ Activity.Name }}|{{ Activity.Artists[0].Name }}|{{ Activity.Album.Name }}|{{ Activity.DurationMs }}",
            MakeTrack(), StartedAgo(5));

        title.Should().Be("Song|Artist|Album|210000");
    }

    [Fact]
    public void ReadmeClockExample_PadsSeconds()
    {
        var title = Render("{{ Activity.ProgressMs // 60000 }}:{{ Activity.ProgressMs // 1000 % 60 | math.format \"00\" }}", MakeTrack(), StartedAgo(65.5));

        title.Should().Be("1:05");
    }

    [Fact]
    public void SameTrack_KeepsAdvancingProgressBetweenRenders()
    {
        var track = MakeTrack();
        var context = StartedAgo(5.5);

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
}
