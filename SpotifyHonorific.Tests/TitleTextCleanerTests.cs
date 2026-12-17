using FluentAssertions;
using SpotifyHonorific.Utils;

namespace SpotifyHonorific.Tests;

public class TitleTextCleanerTests
{
    [Theory]
    [InlineData("♪BLADETEKK - angelhard♪", "BLADETEKK - angelhard")]
    [InlineData("«DEMON»", "DEMON")]
    [InlineData("★  Dreaming   ♡ ", "Dreaming")]
    [InlineData("♪Don't Stop - Fleetwood Mac & Friends♪", "Don't Stop - Fleetwood Mac & Friends")]
    [InlineData("", "")]
    [InlineData("♪★♡«»", "")]
    [InlineData("02:56 / 04:04", "")]
    [InlineData("♪ Numb 1:23 ♪", "Numb")]
    [InlineData("♪505♪", "505")]
    [InlineData("Requiem, K. 626: Offertory", "Requiem, K. 626 Offertory")]
    public void Clean_DropsDecorationAndTimersButKeepsTheSong(string raw, string expected)
    {
        TitleTextCleaner.Clean(raw).Should().Be(expected);
    }
}
