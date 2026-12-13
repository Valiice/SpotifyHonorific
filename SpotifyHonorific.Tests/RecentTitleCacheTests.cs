using FluentAssertions;
using SpotifyHonorific.Core;
using SpotifyHonorific.Utils;

namespace SpotifyHonorific.Tests;

public class RecentTitleCacheTests
{
    private static readonly DateTime BaseTime = new(2026, 7, 4, 12, 0, 0);

    [Fact]
    public void Record_PlaceholderText_NotRecorded()
    {
        var cache = new RecentTitleCache();

        cache.Record("Xm'zora Tia", "Listening to Spotify", BaseTime);

        cache.BuildSearchQuery("Xm'zora Tia", BaseTime).Should().BeNull();
    }

    [Fact]
    public void Record_SingleRealValue_BuildSearchQueryReturnsThatValue()
    {
        var cache = new RecentTitleCache();

        cache.Record("Xm'zora Tia", "DECADANCE", BaseTime);

        cache.BuildSearchQuery("Xm'zora Tia", BaseTime).Should().Be("DECADANCE");
    }

    [Fact]
    public void Record_NewTextAfterLongStaticTitle_StartsANewSong()
    {
        var cache = new RecentTitleCache();

        for (var seconds = 0; seconds <= 84; seconds += 3)
        {
            cache.Record("Autumn Tears", "Dead Boy Faceless 1-7", BaseTime.AddSeconds(seconds));
        }
        cache.Record("Autumn Tears", "Catch Em Fore They Slice", BaseTime.AddSeconds(87));

        cache.BuildSearchQuery("Autumn Tears", BaseTime.AddSeconds(87)).Should().Be("Catch Em Fore They Slice");
    }

    [Fact]
    public void Record_TwentySecondPhases_StillPairSongAndArtist()
    {
        var cache = new RecentTitleCache();

        for (var seconds = 0; seconds <= 18; seconds += 3)
        {
            cache.Record("Long Phases", "Here All Night", BaseTime.AddSeconds(seconds));
        }
        cache.Record("Long Phases", "Demi Lovato", BaseTime.AddSeconds(21));

        cache.BuildSearchQuery("Long Phases", BaseTime.AddSeconds(21)).Should().Be("Here All Night Demi Lovato");
    }

    [Fact]
    public void Record_SongAfterLongStaticTitle_PairsOnceItCycles()
    {
        var cache = new RecentTitleCache();

        for (var seconds = 0; seconds <= 84; seconds += 3)
        {
            cache.Record("Autumn Tears", "Dead Boy Faceless 1-7", BaseTime.AddSeconds(seconds));
        }
        cache.Record("Autumn Tears", "Catch Em Fore They Slice", BaseTime.AddSeconds(87));
        cache.Record("Autumn Tears", "Faceless 1-7", BaseTime.AddSeconds(97));

        cache.BuildSearchQuery("Autumn Tears", BaseTime.AddSeconds(97)).Should().Be("Catch Em Fore They Slice Faceless 1-7");
    }

    [Fact]
    public void Record_TwoDistinctRealValues_BuildSearchQueryJoinsBoth()
    {
        var cache = new RecentTitleCache();

        cache.Record("Xm'zora Tia", "DECADANCE", BaseTime);
        cache.Record("Xm'zora Tia", "MEJIBRAY", BaseTime.AddSeconds(10));

        cache.BuildSearchQuery("Xm'zora Tia", BaseTime.AddSeconds(10)).Should().Be("DECADANCE MEJIBRAY");
    }

    [Fact]
    public void Record_SameValueRepeated_DoesNotDuplicateInQuery()
    {
        var cache = new RecentTitleCache();

        cache.Record("Xm'zora Tia", "DECADANCE", BaseTime);
        cache.Record("Xm'zora Tia", "DECADANCE", BaseTime.AddSeconds(3));
        cache.Record("Xm'zora Tia", "DECADANCE", BaseTime.AddSeconds(6));

        cache.BuildSearchQuery("Xm'zora Tia", BaseTime.AddSeconds(6)).Should().Be("DECADANCE");
    }

    [Fact]
    public void Record_ThirdDistinctValue_StartsANewSongWithoutTheOldTexts()
    {
        var cache = new RecentTitleCache();

        cache.Record("Xm'zora Tia", "First", BaseTime);
        cache.Record("Xm'zora Tia", "Second", BaseTime.AddSeconds(10));
        cache.Record("Xm'zora Tia", "Third", BaseTime.AddSeconds(20));

        cache.BuildSearchQuery("Xm'zora Tia", BaseTime.AddSeconds(20)).Should().Be("Third");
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
            cache.Record("Max Impala", title, BaseTime.AddSeconds(second));
            if (second >= 21) seen.Add(cache.DescribeSong("Max Impala", BaseTime.AddSeconds(second)));
        }

        seen.Should().Equal("Sao Paulo · The Weeknd");
    }

    [Fact]
    public void SongChange_NeverPairsTheOldSongWithTheNewOne()
    {
        var cache = new RecentTitleCache();
        cache.Record("Max Impala", "Sao Paulo", BaseTime);
        cache.Record("Max Impala", "The Weeknd", BaseTime.AddSeconds(10));
        cache.Record("Max Impala", "Sao Paulo", BaseTime.AddSeconds(20));

        cache.Record("Max Impala", "Timeless", BaseTime.AddSeconds(23));

        cache.BuildSearchQuery("Max Impala", BaseTime.AddSeconds(23)).Should().Be("Timeless");
    }

    [Fact]
    public void Record_NewTrackAfterACompletePair_DropsBothOldTexts()
    {
        var cache = new RecentTitleCache();

        cache.Record("Xm'zora Tia", "TrackA", BaseTime);
        cache.Record("Xm'zora Tia", "ArtistB", BaseTime.AddSeconds(5));
        cache.Record("Xm'zora Tia", "TrackA", BaseTime.AddSeconds(10));
        cache.Record("Xm'zora Tia", "TrackC", BaseTime.AddSeconds(15));

        cache.GetFreshSamples("Xm'zora Tia", BaseTime.AddSeconds(15))
            .Should().Equal("TrackC");
        cache.BuildSearchQuery("Xm'zora Tia", BaseTime.AddSeconds(15)).Should().Be("TrackC");
    }

    [Fact]
    public void BuildSearchQuery_NoSamplesRecorded_ReturnsNull()
    {
        var cache = new RecentTitleCache();

        cache.BuildSearchQuery("Xm'zora Tia", BaseTime).Should().BeNull();
    }

    [Fact]
    public void BuildSearchQuery_SamplesExpired_ReturnsNull()
    {
        var cache = new RecentTitleCache();

        cache.Record("Xm'zora Tia", "DECADANCE", BaseTime);

        cache.BuildSearchQuery("Xm'zora Tia", BaseTime.AddSeconds(41)).Should().BeNull();
    }

    [Fact]
    public void Record_DifferentCharacters_AreIndependent()
    {
        var cache = new RecentTitleCache();

        cache.Record("Xm'zora Tia", "DECADANCE", BaseTime);
        cache.Record("Va Li", "Traffic - Radio Edit", BaseTime);

        cache.BuildSearchQuery("Xm'zora Tia", BaseTime).Should().Be("DECADANCE");
        cache.BuildSearchQuery("Va Li", BaseTime).Should().Be("Traffic - Radio Edit");
    }

    [Fact]
    public void BuildSearchQuery_NewestSampleHasTrackArtistPattern_UsedAloneWithoutOlderSample()
    {
        // The person changed songs: an old bare sample is still cached when a
        // complete "Track - Artist" title arrives. Combining them corrupted
        // the search (queued a wrong song by the leftover artist).
        var cache = new RecentTitleCache();

        cache.Record("Maki Shimada", "AGORA", BaseTime);
        cache.Record("Maki Shimada", "FATE - Alan Walker Ava Max", BaseTime.AddSeconds(10));

        cache.BuildSearchQuery("Maki Shimada", BaseTime.AddSeconds(10)).Should().Be("FATE - Alan Walker Ava Max");
    }

    [Fact]
    public void BuildSearchQuery_SamplesFurtherApartThanOneCycle_OnlyNewestUsed()
    {
        // A gap larger than one template cycle (~15s between phases) likely
        // straddles a song change, so the older sample must not be joined in.
        var cache = new RecentTitleCache();

        cache.Record("Xm'zora Tia", "Old Song Leftover", BaseTime);
        cache.Record("Xm'zora Tia", "MEJIBRAY", BaseTime.AddSeconds(20));

        cache.BuildSearchQuery("Xm'zora Tia", BaseTime.AddSeconds(20)).Should().Be("MEJIBRAY");
    }

    [Fact]
    public void Record_PlaybackTimerJunk_NotRecorded()
    {
        var cache = new RecentTitleCache();

        cache.Record("Maki Shimada", TitleTextCleaner.Clean("02:56 / 04:04"), BaseTime);

        cache.BuildSearchQuery("Maki Shimada", BaseTime).Should().BeNull();
    }

    [Fact]
    public void Record_PlaybackTimerJunk_DoesNotPolluteExistingSamples()
    {
        var cache = new RecentTitleCache();

        cache.Record("Maki Shimada", "The Phoenix", BaseTime);
        cache.Record("Maki Shimada", TitleTextCleaner.Clean("02:56 / 04:04"), BaseTime.AddSeconds(10));

        cache.BuildSearchQuery("Maki Shimada", BaseTime.AddSeconds(10)).Should().Be("The Phoenix");
    }

    [Fact]
    public void Record_Placeholder_MarksCharacterAsKnownSpotifyListener()
    {
        var cache = new RecentTitleCache();

        cache.Record("Xm'zora Tia", "Listening to Spotify", BaseTime);

        cache.IsKnownSpotifyListener("Xm'zora Tia").Should().BeTrue();
    }

    [Fact]
    public void IsKnownSpotifyListener_NeverShowedPlaceholder_ReturnsFalse()
    {
        var cache = new RecentTitleCache();

        cache.Record("Maki Shimada", "FATE - Alan Walker Ava Max", BaseTime);

        cache.IsKnownSpotifyListener("Maki Shimada").Should().BeFalse();
    }

    [Fact]
    public void GetDiagnosticSnapshot_CoversSampledAndListenerOnlyCharacters()
    {
        var cache = new RecentTitleCache();
        cache.Record("Aya Brea", "Some Song Title", BaseTime);
        cache.Record("Kaine Mana", "Listening to Spotify", BaseTime); // placeholder: listener only

        var snapshot = cache.GetDiagnosticSnapshot(BaseTime);

        snapshot.Should().HaveCount(2);
        snapshot.Should().Contain(s => s.CharacterName == "Aya Brea" && !s.KnownListener && s.FreshSampleCount == 1);
        snapshot.Should().Contain(s => s.CharacterName == "Kaine Mana" && s.KnownListener && s.FreshSampleCount == 0);
    }
}
