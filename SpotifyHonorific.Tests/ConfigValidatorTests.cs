using FluentAssertions;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Configuration;

namespace SpotifyHonorific.Tests;

public class ConfigValidatorTests
{
    [Fact]
    public void Defaults_AreValid()
    {
        ConfigValidator.Validate(TestDoubles.LoggedInConfig([.. ActivityConfig.GetDefaults()]), out var errors).Should().BeTrue();
        errors.Should().BeEmpty();
    }

    [Fact]
    public void MissingLogin_IsReported()
    {
        var config = TestDoubles.LoggedInConfig();
        config.SpotifyRefreshToken = string.Empty;

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.Contains("authentication required"));
    }

    [Theory]
    [InlineData(SongSource.LocalSpotify)]
    [InlineData(SongSource.LocalAnyPlayer)]
    public void Defaults_AreValidInLocalModes(SongSource source)
    {
        var config = TestDoubles.LoggedInConfig([.. ActivityConfig.GetDefaults()]);
        config.SongSource = source;
        config.ActiveConfigId = config.ActivityConfigs[0].Id;

        ConfigValidator.Validate(config, out var errors).Should().BeTrue();
    }

    [Theory]
    [InlineData(SongSource.LocalSpotify)]
    [InlineData(SongSource.LocalAnyPlayer)]
    public void LocalModes_NeedNoSpotifyLogin(SongSource source)
    {
        var config = TestDoubles.LoggedInConfig([.. ActivityConfig.GetDefaults()]);
        config.SpotifyClientId = string.Empty;
        config.SpotifyRefreshToken = string.Empty;
        config.SongSource = source;

        ConfigValidator.Validate(config, out var errors).Should().BeTrue();
    }

    [Fact]
    public void SpotifyOnlyFieldInActiveTemplate_IsReportedOnlyInLocalModes()
    {
        var release = new ActivityConfig { Name = "Release", TitleTemplate = "{{ Activity.Name }} {{ Activity.Album.ReleaseDate }}" };
        var config = TestDoubles.LoggedInConfig(release);
        config.ActiveConfigId = release.Id;

        ConfigValidator.Validate(config, out var accountErrors);
        config.SongSource = SongSource.LocalSpotify;
        ConfigValidator.Validate(config, out var offlineErrors);

        accountErrors.Should().BeEmpty();
        offlineErrors.Should().ContainSingle(e => e.StartsWith("'Release': uses Album.ReleaseDate."));
    }

    [Fact]
    public void SpotifyOnlyField_IsReportedForTheFallbackActiveConfig()
    {
        var config = TestDoubles.LoggedInConfig(new ActivityConfig { Name = "Release", TitleTemplate = "{{ Activity.Album.ReleaseDate }}" });
        config.SongSource = SongSource.LocalSpotify;
        config.ActiveConfigId = string.Empty;

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.StartsWith("'Release': uses Album.ReleaseDate."));
    }

    [Fact]
    public void DeletingTheLastConfigThenAddingOne_MakesTheNewOneActive()
    {
        var only = new ActivityConfig { Name = "Only", TitleTemplate = "x" };
        var added = new ActivityConfig { Name = "New", TitleTemplate = "x" };
        var config = TestDoubles.LoggedInConfig(only);
        config.ActiveConfigId = only.Id;

        config.RemoveConfig(only);
        config.ActiveConfigId.Should().BeEmpty();
        config.AddConfigs([added]);

        config.ActiveConfigId.Should().Be(added.Id);
    }

    [Theory]
    [InlineData(SongSource.SpotifyAccount)]
    [InlineData(SongSource.LocalSpotify)]
    [InlineData(SongSource.LocalAnyPlayer)]
    public void CoverArt_IsReportedInEveryMode(SongSource source)
    {
        var config = TestDoubles.LoggedInConfig(new ActivityConfig { Name = "Art", TitleTemplate = "{{ Activity.Album.Images[0].Url }}" });
        config.SongSource = source;

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.StartsWith("'Art': Cover art"));
    }

    [Fact]
    public void BrokenTitleTemplate_IsReported()
    {
        var config = TestDoubles.LoggedInConfig(new ActivityConfig { Name = "Broken", TitleTemplate = "{{ if }}" });

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.StartsWith("'Broken': Invalid title template syntax"));
    }

    [Fact]
    public void ColourOutsideTheNormalizedRange_IsReported()
    {
        var config = TestDoubles.LoggedInConfig(new ActivityConfig { Name = "Loud", TitleTemplate = "x", Color = new System.Numerics.Vector3(2, 0, 0) });

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.Contains("Color values must be between 0 and 1"));
    }
}
