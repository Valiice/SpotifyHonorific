using FluentAssertions;
using SpotifyHonorific.Utils;

namespace SpotifyHonorific.Tests;

public class SpotifyPlaceholderDetectorTests
{
    [Theory]
    [InlineData("Listening to Spotify", true)]
    [InlineData("listening to spotify", true)]
    [InlineData(" Listening to Spotify ", true)]
    [InlineData("DECADANCE", false)]
    [InlineData("", false)]
    public void IsPlaceholder_MatchesSpotifysTextInAnyCase(string title, bool expected)
    {
        SpotifyPlaceholderDetector.IsPlaceholder(title).Should().Be(expected);
    }

    [Theory]
    [InlineData("Listening to Spotify", true)]
    [InlineData("02:56 / 04:04", true)]
    [InlineData("", true)]
    [InlineData("♪505♪", false)]
    [InlineData("The Phoenix", false)]
    public void IsNoInfoPhase_TrueForPlaceholdersTimersAndBlanks(string rawTitle, bool expected)
    {
        SpotifyPlaceholderDetector.IsNoInfoPhase(TitleTextCleaner.Clean(rawTitle)).Should().Be(expected);
    }
}
