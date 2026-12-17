using FluentAssertions;
using SpotifyHonorific.Core;

namespace SpotifyHonorific.Tests;

public class NearbyRowFilterTests
{
    private static readonly DateTime Now = new(2026, 7, 4, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("♪ Heart of Stone ♪", false, true)]
    [InlineData("Track - Artist", false, true)]
    [InlineData("Warrior of Light", true, true)]
    [InlineData("Warrior of Light", false, false)]
    public void Matches_OnlyLikelySongs_NeedsASongLookOrAKnownListener(string rawTitle, bool knownListener, bool expected)
    {
        NearbyRowFilter.Matches(rawTitle, null, knownListener, onlyLikelySongs: true, searchFilter: "").Should().Be(expected);
    }

    [Fact]
    public void Matches_AllTitles_LetsAnyTitleThrough()
    {
        NearbyRowFilter.Matches("Warrior of Light", null, knownListener: false, onlyLikelySongs: false, searchFilter: "").Should().BeTrue();
    }

    [Theory]
    [InlineData("stone", true)]
    [InlineData("artist name", true)]
    [InlineData("nothing like it", false)]
    public void Matches_SearchFilter_ChecksRawTitleAndSongIgnoringCase(string searchFilter, bool expected)
    {
        NearbyRowFilter.Matches("♪ Heart of Stone ♪", "Heart of Stone · Artist Name", knownListener: false, onlyLikelySongs: true, searchFilter)
            .Should().Be(expected);
    }

    [Theory]
    [InlineData(10, false)]
    [InlineData(11, true)]
    public void IsStale_AfterTenSeconds(int secondsAgo, bool expected)
    {
        NearbyRowFilter.IsStale(Now.AddSeconds(-secondsAgo), Now).Should().Be(expected);
    }
}
