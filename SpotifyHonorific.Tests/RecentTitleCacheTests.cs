using FluentAssertions;
using SpotifyHonorific.Core;
using SpotifyHonorific.Utils;

namespace SpotifyHonorific.Tests;

public class RecentTitleCacheTests
{
    private static readonly DateTime BaseTime = new(2026, 7, 4, 12, 0, 0);

    private static NearbyPlayerId P(string name, uint homeWorld = 1) => new(name, homeWorld);

    [Fact]
    public void Record_PlaceholderText_NotRecorded()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player"), "Listening to Spotify", BaseTime);

        cache.BuildSearchQuery(P("Test Player"), BaseTime, null).Should().BeNull();
    }

    [Fact]
    public void Record_SingleRealValue_BuildSearchQueryReturnsThatValue()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player"), "DECADANCE", BaseTime);

        cache.BuildSearchQuery(P("Test Player"), BaseTime, null)!.Text.Should().Be("DECADANCE");
    }

    [Fact]
    public void Record_NewTextAfterLongStaticTitle_StartsANewSong()
    {
        var cache = new RecentTitleCache();

        for (var seconds = 0; seconds <= 84; seconds += 3)
        {
            cache.Record(P("Alpha Tester"), "Dead Boy Faceless 1-7", BaseTime.AddSeconds(seconds));
        }
        cache.Record(P("Alpha Tester"), "Catch Em Fore They Slice", BaseTime.AddSeconds(87));

        cache.BuildSearchQuery(P("Alpha Tester"), BaseTime.AddSeconds(87), null)!.Text.Should().Be("Catch Em Fore They Slice");
    }

    [Fact]
    public void Record_TwentySecondPhases_StillPairSongAndArtist()
    {
        var cache = new RecentTitleCache();

        for (var seconds = 0; seconds <= 18; seconds += 3)
        {
            cache.Record(P("Beta Tester"), "Here All Night", BaseTime.AddSeconds(seconds));
        }
        cache.Record(P("Beta Tester"), "Demi Lovato", BaseTime.AddSeconds(21));

        cache.BuildSearchQuery(P("Beta Tester"), BaseTime.AddSeconds(21), null)!.Text.Should().Be("Here All Night Demi Lovato");
    }

    [Fact]
    public void Record_SongAfterLongStaticTitle_PairsOnceItCycles()
    {
        var cache = new RecentTitleCache();

        for (var seconds = 0; seconds <= 84; seconds += 3)
        {
            cache.Record(P("Alpha Tester"), "Dead Boy Faceless 1-7", BaseTime.AddSeconds(seconds));
        }
        cache.Record(P("Alpha Tester"), "Catch Em Fore They Slice", BaseTime.AddSeconds(87));
        cache.Record(P("Alpha Tester"), "Faceless 1-7", BaseTime.AddSeconds(97));

        cache.BuildSearchQuery(P("Alpha Tester"), BaseTime.AddSeconds(97), null)!.Text.Should().Be("Catch Em Fore They Slice Faceless 1-7");
    }

    [Fact]
    public void Record_TwoDistinctRealValues_BuildSearchQueryJoinsBoth()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player"), "DECADANCE", BaseTime);
        cache.Record(P("Test Player"), "MEJIBRAY", BaseTime.AddSeconds(10));

        cache.BuildSearchQuery(P("Test Player"), BaseTime.AddSeconds(10), null)!.Text.Should().Be("DECADANCE MEJIBRAY");
    }

    [Fact]
    public void Record_SameValueRepeated_DoesNotDuplicateInQuery()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player"), "DECADANCE", BaseTime);
        cache.Record(P("Test Player"), "DECADANCE", BaseTime.AddSeconds(3));
        cache.Record(P("Test Player"), "DECADANCE", BaseTime.AddSeconds(6));

        cache.BuildSearchQuery(P("Test Player"), BaseTime.AddSeconds(6), null)!.Text.Should().Be("DECADANCE");
    }

    [Fact]
    public void Record_ThirdDistinctValue_StartsANewSongWithoutTheOldTexts()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player"), "First", BaseTime);
        cache.Record(P("Test Player"), "Second", BaseTime.AddSeconds(10));
        cache.Record(P("Test Player"), "Third", BaseTime.AddSeconds(20));

        cache.BuildSearchQuery(P("Test Player"), BaseTime.AddSeconds(20), null)!.Text.Should().Be("Third");
    }

    [Fact]
    public void CyclingTitle_ReadsTheSameInEveryPhase()
    {
        var cache = new RecentTitleCache();
        var seen = new HashSet<string?>();

        // Default template: 10s filler, 10s track, 10s artist, polled every 3s.
        for (var second = 12; second <= 120; second += 3)
        {
            var phase = second % 30;
            var title = phase < 10 ? "Listening to Spotify" : phase < 20 ? "Sao Paulo" : "The Weeknd";
            cache.Record(P("Gamma Tester"), title, BaseTime.AddSeconds(second));
            if (second >= 21) seen.Add(cache.DescribeSong(P("Gamma Tester"), BaseTime.AddSeconds(second)));
        }

        seen.Should().Equal("Sao Paulo · The Weeknd");
    }

    [Fact]
    public void SongChange_NeverPairsTheOldSongWithTheNewOne()
    {
        var cache = new RecentTitleCache();
        cache.Record(P("Gamma Tester"), "Sao Paulo", BaseTime);
        cache.Record(P("Gamma Tester"), "The Weeknd", BaseTime.AddSeconds(10));
        cache.Record(P("Gamma Tester"), "Sao Paulo", BaseTime.AddSeconds(20));

        cache.Record(P("Gamma Tester"), "Timeless", BaseTime.AddSeconds(23));

        cache.BuildSearchQuery(P("Gamma Tester"), BaseTime.AddSeconds(23), null)!.Text.Should().Be("Timeless");
    }

    [Fact]
    public void Record_NewTrackAfterACompletePair_DropsBothOldTexts()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player"), "TrackA", BaseTime);
        cache.Record(P("Test Player"), "ArtistB", BaseTime.AddSeconds(5));
        cache.Record(P("Test Player"), "TrackA", BaseTime.AddSeconds(10));
        cache.Record(P("Test Player"), "TrackC", BaseTime.AddSeconds(15));

        cache.GetFreshSamples(P("Test Player"), BaseTime.AddSeconds(15))
            .Should().Equal("TrackC");
        cache.BuildSearchQuery(P("Test Player"), BaseTime.AddSeconds(15), null)!.Text.Should().Be("TrackC");
    }

    [Fact]
    public void BuildSearchQuery_NoSamplesRecorded_ReturnsNull()
    {
        var cache = new RecentTitleCache();

        cache.BuildSearchQuery(P("Test Player"), BaseTime, null).Should().BeNull();
    }

    [Fact]
    public void BuildSearchQuery_SamplesExpired_ReturnsNull()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player"), "DECADANCE", BaseTime);

        cache.BuildSearchQuery(P("Test Player"), BaseTime.AddSeconds(41), null).Should().BeNull();
    }

    [Fact]
    public void Record_DifferentCharacters_AreIndependent()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player"), "DECADANCE", BaseTime);
        cache.Record(P("Delta Tester"), "Traffic - Radio Edit", BaseTime);

        cache.BuildSearchQuery(P("Test Player"), BaseTime, null)!.Text.Should().Be("DECADANCE");
        cache.BuildSearchQuery(P("Delta Tester"), BaseTime, null)!.Text.Should().Be("Traffic - Radio Edit");
    }

    [Fact]
    public void BuildSearchQuery_NewestSampleHasTrackArtistPattern_UsedAloneWithoutOlderSample()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Alpha Tester"), "AGORA", BaseTime);
        cache.Record(P("Alpha Tester"), "FATE - Alan Walker Ava Max", BaseTime.AddSeconds(10));

        cache.BuildSearchQuery(P("Alpha Tester"), BaseTime.AddSeconds(10), null)!.Text.Should().Be("FATE - Alan Walker Ava Max");
    }

    [Fact]
    public void BuildSearchQuery_SamplesFurtherApartThanOneCycle_OnlyNewestUsed()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player"), "Old Song Leftover", BaseTime);
        cache.Record(P("Test Player"), "MEJIBRAY", BaseTime.AddSeconds(20));

        cache.BuildSearchQuery(P("Test Player"), BaseTime.AddSeconds(20), null)!.Text.Should().Be("MEJIBRAY");
    }

    [Fact]
    public void Record_PlaybackTimerJunk_NotRecorded()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Alpha Tester"), TitleTextCleaner.Clean("02:56 / 04:04"), BaseTime);

        cache.BuildSearchQuery(P("Alpha Tester"), BaseTime, null).Should().BeNull();
    }

    [Fact]
    public void Record_PlaybackTimerJunk_DoesNotPolluteExistingSamples()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Alpha Tester"), "The Phoenix", BaseTime);
        cache.Record(P("Alpha Tester"), TitleTextCleaner.Clean("02:56 / 04:04"), BaseTime.AddSeconds(10));

        cache.BuildSearchQuery(P("Alpha Tester"), BaseTime.AddSeconds(10), null)!.Text.Should().Be("The Phoenix");
    }

    [Fact]
    public void Record_Placeholder_MarksCharacterAsKnownSpotifyListener()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player"), "Listening to Spotify", BaseTime);

        cache.IsKnownSpotifyListener(P("Test Player")).Should().BeTrue();
    }

    [Fact]
    public void IsKnownSpotifyListener_NeverShowedPlaceholder_ReturnsFalse()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Alpha Tester"), "FATE - Alan Walker Ava Max", BaseTime);

        cache.IsKnownSpotifyListener(P("Alpha Tester")).Should().BeFalse();
    }

    [Fact]
    public void GetDiagnosticSnapshot_CoversSampledAndListenerOnlyCharacters()
    {
        var cache = new RecentTitleCache();
        cache.Record(P("Test Player"), "Some Song Title", BaseTime);
        cache.Record(P("Beta Tester"), "Listening to Spotify", BaseTime);

        var snapshot = cache.GetDiagnosticSnapshot(BaseTime);

        snapshot.Should().HaveCount(2);
        snapshot.Should().Contain(s => s.CharacterName == "Test Player" && !s.KnownListener && s.FreshSampleCount == 1);
        snapshot.Should().Contain(s => s.CharacterName == "Beta Tester" && s.KnownListener && s.FreshSampleCount == 0);
    }

    [Fact]
    public void Record_SameNameOnAnotherWorld_IsIndependent()
    {
        var cache = new RecentTitleCache();

        cache.Record(P("Test Player", 1), "DECADANCE", BaseTime);
        cache.Record(P("Test Player", 2), "Listening to Spotify", BaseTime);

        cache.BuildSearchQuery(P("Test Player", 2), BaseTime, null).Should().BeNull();
        cache.IsKnownSpotifyListener(P("Test Player", 1)).Should().BeFalse();
    }

    [Fact]
    public void Record_NewListener_DropsListenersWithOnlyExpiredSamples()
    {
        var cache = new RecentTitleCache();
        cache.Record(P("Alpha Tester"), "DECADANCE", BaseTime);
        cache.Record(P("Beta Tester"), "MEJIBRAY", BaseTime.AddSeconds(30));

        cache.Record(P("Gamma Tester"), "The Phoenix", BaseTime.AddSeconds(41));

        cache.GetDiagnosticSnapshot(BaseTime.AddSeconds(41)).Select(s => s.CharacterName)
            .Should().Equal("Beta Tester", "Gamma Tester");
    }

    [Fact]
    public void Record_PlaceholderPastListenerCap_ForgetsTheLongestUnseen()
    {
        var cache = new RecentTitleCache();
        for (var i = 0; i < 200; i++)
        {
            cache.Record(P($"Tester {i}"), "Listening to Spotify", BaseTime.AddSeconds(i));
        }
        cache.Record(P("Tester 0"), "Listening to Spotify", BaseTime.AddSeconds(300));

        cache.Record(P("Tester 200"), "Listening to Spotify", BaseTime.AddSeconds(301));

        cache.IsKnownSpotifyListener(P("Tester 0")).Should().BeTrue();
        cache.IsKnownSpotifyListener(P("Tester 1")).Should().BeFalse();
        cache.IsKnownSpotifyListener(P("Tester 200")).Should().BeTrue();
    }

    [Fact]
    public void BuildSearchQuery_FreshSamples_WinOverTheFallbackTitle()
    {
        var cache = new RecentTitleCache();
        cache.Record(P("Test Player"), "DECADANCE", BaseTime);
        cache.Record(P("Test Player"), "MEJIBRAY", BaseTime.AddSeconds(10));

        var query = cache.BuildSearchQuery(P("Test Player"), BaseTime.AddSeconds(10), "♪ Listening to Spotify ♪")!;

        query.Text.Should().Be("DECADANCE MEJIBRAY");
        query.Hints.Should().Equal("DECADANCE", "MEJIBRAY");
    }

    [Fact]
    public void BuildSearchQuery_NoSamples_UsesTheCleanedFallbackTitle()
    {
        var cache = new RecentTitleCache();

        var query = cache.BuildSearchQuery(P("Test Player"), BaseTime, "♪ Heart of Stone ♪")!;

        query.Text.Should().Be("Heart of Stone");
        query.Hints.Should().Equal("Heart of Stone");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("♪ Listening to Spotify ♪")]
    [InlineData("02:56 / 04:04")]
    public void BuildSearchQuery_NoSamplesAndNoUsableFallback_ReturnsNull(string? fallbackTitle)
    {
        var cache = new RecentTitleCache();

        cache.BuildSearchQuery(P("Test Player"), BaseTime, fallbackTitle).Should().BeNull();
    }
}
