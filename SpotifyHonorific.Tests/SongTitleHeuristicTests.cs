using FluentAssertions;
using SpotifyHonorific.Utils;

namespace SpotifyHonorific.Tests;

public class SongTitleHeuristicTests
{
    [Theory]
    [InlineData("♪ Track - Artist ♪", true)]
    [InlineData("🎵 Track 🎵", true)]
    [InlineData("BLADETEKK - angelhard", true)]
    [InlineData("Once and Future King", false)]
    [InlineData("trash, scum and unnecessary", false)]
    [InlineData("", false)]
    [InlineData("- leading dash", false)]
    public void LooksLikeSong_NeedsANoteOrATrackDashArtist(string title, bool expected)
    {
        SongTitleHeuristic.LooksLikeSong(title).Should().Be(expected);
    }
}
