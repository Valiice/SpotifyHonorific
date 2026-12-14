using SpotifyHonorific.Core;
using Xunit;

namespace SpotifyHonorific.Tests;

public class ChangelogTests
{
    private const string Sample = """
        # Changelog

        ## 1.2.0 (2026-12-14)
        Faster scans.
        - New: Party view
        - fixed: crash on login
        - Plain line

        ## 1.1.0
        - Improved: Icons
        """;

    [Fact]
    public void ParsesReleasesKindsAndSummary()
    {
        var releases = Changelog.Parse(Sample);

        Assert.Equal(2, releases.Count);
        Assert.Equal(new Version(1, 2, 0, 0), releases[0].Version);
        Assert.Equal("2026-12-14", releases[0].Date);
        Assert.Equal("Faster scans.", releases[0].Summary);
        Assert.Equal(
            [new Change(ChangeKind.New, "Party view"), new Change(ChangeKind.Fixed, "crash on login"), new Change(ChangeKind.Note, "Plain line")],
            releases[0].Changes);
        Assert.Equal(string.Empty, releases[1].Date);
    }

    [Fact]
    public void UnseenSkipsFreshInstallAndSeenReleases()
    {
        var releases = Changelog.Parse(Sample);

        Assert.Empty(Changelog.Unseen(releases, null, freshInstall: true));
        Assert.Empty(Changelog.Unseen(releases, "1.2.0", freshInstall: false));
        Assert.Equal([new Version(1, 2, 0, 0)], Changelog.Unseen(releases, "1.1.0.0", freshInstall: false).Select(r => r.Version));
    }

    [Fact]
    public void PlayerUpdatingFromBeforeTheChangelogSeesOnlyTheNewestRelease()
    {
        var releases = Changelog.Parse(Sample);

        Assert.Equal([new Version(1, 2, 0, 0)], Changelog.Unseen(releases, null, freshInstall: false).Select(r => r.Version));
        Assert.Empty(Changelog.Unseen([], null, freshInstall: false));
    }

    [Fact]
    public void ShippedDropsNotesWrittenAheadOfTheBuild()
    {
        var releases = Changelog.Parse(Sample);

        Assert.Equal([new Version(1, 1, 0, 0)], Changelog.Shipped(releases, new Version(1, 1, 0)).Select(r => r.Version));
        Assert.Equal(2, Changelog.Shipped(releases, new Version(1, 2, 0, 0)).Count);
    }

    [Fact]
    public void HeadingsAcceptAVPrefixAndIgnoreTextBeforeTheFirstRelease()
    {
        var releases = Changelog.Parse("intro\n- not a change\n## v2.0.0\r\n- Fixed: x\r\n");

        Assert.Equal(new Version(2, 0, 0, 0), Assert.Single(releases).Version);
        Assert.Equal([new Change(ChangeKind.Fixed, "x")], releases[0].Changes);
    }

    [Fact]
    public void UnknownOrNumericPrefixesStayPlainNotes()
    {
        var releases = Changelog.Parse("## 1.0.0\n- 2026: year\n- Note: kept whole\n");

        Assert.Equal([new Change(ChangeKind.Note, "2026: year"), new Change(ChangeKind.Note, "Note: kept whole")], releases[0].Changes);
    }

    [Fact]
    public void EmptyTextHasNoReleases() => Assert.Empty(Changelog.Parse(string.Empty));
}
