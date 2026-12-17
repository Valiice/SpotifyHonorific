using FluentAssertions;
using SpotifyHonorific.Core;

namespace SpotifyHonorific.Tests;

public class LinuxMediaReaderTests
{
    // Captured from gdbus 2.80 against fake MPRIS players.
    private const string Captured = """
@@player org.mpris.MediaPlayer2.spotify
({'PlaybackStatus': <'Playing'>, 'Position': <int64 42000000>, 'Metadata': <{'xesam:title': <"Don't Stop \"Me\" \\ Now">, 'xesam:artist': <['Queen', 'Freddie Mercury']>, 'mpris:length': <int64 209000000>, 'xesam:album': <'Jazz'>}>},)
@@player org.mpris.MediaPlayer2.chromium.instance1234
({'PlaybackStatus': <'Paused'>, 'Position': <int64 0>, 'Metadata': <{'xesam:title': <'日本語 タイトル 🎵'>, 'xesam:artist': <['アーティスト']>, 'mpris:length': <int64 0>}>},)
@@player org.mpris.MediaPlayer2.vlc
({'PlaybackStatus': <'Playing'>, 'Position': <int64 1000000>, 'Metadata': <{'xesam:title': <'line one\nline two'>, 'xesam:artist': <@as []>, 'mpris:length': <int64 180000000>, 'xesam:album': <''>}>},)
""";

    private static readonly DateTimeOffset Now = new(2026, 12, 16, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Parse_ReadsEveryPlayer()
    {
        var players = LinuxMediaReader.Parse(Captured, Now);

        players.Select(p => p.Session.AppId).Should().Equal("spotify", "chromium.instance1234", "vlc");
        players.Select(p => p.Session.IsPlaying).Should().Equal(true, false, true);
    }

    [Fact]
    public void Parse_UnescapesQuotesAndBackslashes()
    {
        var spotify = LinuxMediaReader.Parse(Captured, Now)[0].Track;

        spotify.Title.Should().Be("Don't Stop \"Me\" \\ Now");
        spotify.Artists.Should().Equal("Queen", "Freddie Mercury");
        spotify.Album.Should().Be("Jazz");
        spotify.Position.Should().Be(TimeSpan.FromSeconds(42));
        spotify.EndTime.Should().Be(TimeSpan.FromSeconds(209));
        spotify.LastUpdated.Should().Be(Now);
    }

    [Fact]
    public void Parse_KeepsUnicodeAndHandlesMissingAlbum()
    {
        var chromium = LinuxMediaReader.Parse(Captured, Now)[1].Track;

        chromium.Title.Should().Be("日本語 タイトル 🎵");
        chromium.Artists.Should().Equal("アーティスト");
        chromium.Album.Should().BeEmpty();
    }

    [Fact]
    public void Parse_HandlesNewlinesAndEmptyArtistList()
    {
        var vlc = LinuxMediaReader.Parse(Captured, Now)[2].Track;

        vlc.Title.Should().Be("line one\nline two");
        vlc.Artists.Should().BeEmpty();
    }

    [Fact]
    public void Parse_ReadsUnsignedLength()
    {
        const string output = "@@player org.mpris.MediaPlayer2.spotify\n({'PlaybackStatus': <'Playing'>, 'Metadata': <{'xesam:title': <'A'>, 'mpris:length': <uint64 5000000>}>},)\n";

        var track = LinuxMediaReader.Parse(output, Now)[0].Track;

        track.EndTime.Should().Be(TimeSpan.FromSeconds(5));
        track.Position.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void Parse_KeepsArtistsWithBrackets()
    {
        const string output = "@@player org.mpris.MediaPlayer2.spotify\n({'PlaybackStatus': <'Playing'>, 'Metadata': <{'xesam:title': <'A'>, 'xesam:artist': <['[Alexandros]', 'B']>}>},)\n";

        var track = LinuxMediaReader.Parse(output, Now)[0].Track;

        track.Artists.Should().Equal("[Alexandros]", "B");
    }

    [Fact]
    public void Parse_SurvivesOutputCutOffAnywhere()
    {
        for (var length = 0; length <= Captured.Length; length++)
        {
            var cut = Captured[..length];
            var parse = () => LinuxMediaReader.Parse(cut, Now);
            parse.Should().NotThrow($"output cut at {length}");
        }
    }

    [Fact]
    public void Parse_SurvivesMangledOutput()
    {
        var random = new Random(1234);
        const string noise = "'\\\"<>[]{}@,:\n ";
        for (var i = 0; i < 5000; i++)
        {
            var mangled = Captured.ToCharArray();
            for (var j = 0; j < 8; j++) mangled[random.Next(mangled.Length)] = noise[random.Next(noise.Length)];
            var text = new string(mangled);
            var parse = () => LinuxMediaReader.Parse(text, Now);
            parse.Should().NotThrow(text);
        }
    }

    [Fact]
    public void Parse_IgnoresGarbage()
    {
        LinuxMediaReader.Parse("Error: GDBus.Error:org.freedesktop.DBus.Error.ServiceUnknown", Now).Should().BeEmpty();
    }

    [Fact]
    public void Parse_KeepsACommaInsideOneArtistAndReadsTrackInfo()
    {
        const string output = "@@player org.mpris.MediaPlayer2.spotify\n({'PlaybackStatus': <'Playing'>, 'Metadata': <{'xesam:title': <'EARFQUAKE'>, 'xesam:artist': <['Tyler, The Creator']>, 'xesam:albumArtist': <['Tyler, The Creator']>, 'xesam:trackNumber': <9>}>},)\n";

        var track = LinuxMediaReader.Parse(output, Now)[0].Track;

        track.Artists.Should().Equal("Tyler, The Creator");
        track.AlbumArtists.Should().Equal("Tyler, The Creator");
        track.TrackNumber.Should().Be(9);
    }

    [Fact]
    public void Parse_AbsurdLength_DoesNotBreakTheOtherPlayers()
    {
        const string output = "@@player org.mpris.MediaPlayer2.broken\n({'PlaybackStatus': <'Playing'>, 'Metadata': <{'xesam:title': <'A'>, 'mpris:length': <uint64 18446744073709551615>}>},)\n" +
            "@@player org.mpris.MediaPlayer2.vlc\n({'PlaybackStatus': <'Playing'>, 'Metadata': <{'xesam:title': <'B'>, 'mpris:length': <int64 9223372036854775807>}>},)\n";

        var players = LinuxMediaReader.Parse(output, Now);

        players.Select(p => p.Track.Title).Should().Equal("A", "B");
        players[1].Track.EndTime.Should().BeGreaterThan(TimeSpan.FromDays(1));
    }

    [Fact]
    public void OutsideWine_IsNotSupportedAndDoesNotThrow()
    {
        if (!OperatingSystem.IsWindows()) return;

        LinuxMediaReader.IsSupported.Should().BeFalse();
        LinuxMediaReader.FlatpakBlocksPlayers.Should().BeFalse();
    }

    [Fact]
    public void Parse_DecodesCharactersGdbusEscapes()
    {
        const string output = "@@player org.mpris.MediaPlayer2.spotify\n({'PlaybackStatus': <'Playing'>, 'Metadata': <{'xesam:title': <'A\\u200dB\\U0001F600C\\uZZZZ'>}>},)\n";

        var track = LinuxMediaReader.Parse(output, Now)[0].Track;

        track.Title.Should().Be("A\u200dB\U0001F600CuZZZZ");
    }

    [Fact]
    public void Parse_ReadsNumbersOfAnyType()
    {
        const string output = "@@player org.mpris.MediaPlayer2.mpv\n({'PlaybackStatus': <'Playing'>, 'Metadata': <{'xesam:title': <'A'>, 'mpris:length': <180000000.0>, 'xesam:trackNumber': <uint32 4>}>},)\n";

        var track = LinuxMediaReader.Parse(output, Now)[0].Track;

        track.EndTime.Should().Be(TimeSpan.FromSeconds(180));
        track.TrackNumber.Should().Be(4);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("[Application]\nname=dev.goats.xivlauncher\n[Context]\nsockets=x11;pulseaudio;\n", true)]
    [InlineData("[Application]\nname=dev.goats.xivlauncher\n[Session Bus Policy]\norg.mpris.MediaPlayer2.*=talk\n", false)]
    [InlineData("[Application]\nname=com.usebottles.bottles\n[Context]\nsockets=x11;session-bus;\n", false)]
    [InlineData("[Instance]\nextra-args=--none-name=org.mpris.MediaPlayer2.*;\n[Context]\nsockets=x11;\n[Session Bus Policy]\norg.freedesktop.secrets=talk\n", true)]
    public void Flatpak_BlocksPlayersOnlyWithoutBusAccess(string? info, bool blocked)
    {
        LinuxMediaReader.BlocksPlayers(info).Should().Be(blocked);
    }

    [Theory]
    [InlineData(null, "dev.goats.xivlauncher")]
    [InlineData("[Application]\nname=com.usebottles.bottles\nruntime=runtime/org.gnome.Platform\n", "com.usebottles.bottles")]
    [InlineData("[Application]\nname=bad; rm -rf ~\n", "dev.goats.xivlauncher")]
    public void Flatpak_CommandNamesTheRunningApp(string? info, string app)
    {
        LinuxMediaReader.FlatpakAppId(info).Should().Be(app);
    }
}
