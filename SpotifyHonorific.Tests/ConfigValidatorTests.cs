using Dalamud.Plugin;
using FluentAssertions;
using NSubstitute;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Configuration;

namespace SpotifyHonorific.Tests;

public class ConfigValidatorTests
{
    private static Config AuthenticatedConfig(params ActivityConfig[] activityConfigs)
    {
        var config = new Config([.. activityConfigs]);
        config.Initialize(Substitute.For<IDalamudPluginInterface>());
        config.SpotifyClientId = "client-id";
        config.SpotifyRefreshToken = "refresh-token";
        return config;
    }

    [Fact]
    public void Defaults_AreValid()
    {
        ConfigValidator.Validate(AuthenticatedConfig([.. ActivityConfig.GetDefaults()]), out var errors).Should().BeTrue();
        errors.Should().BeEmpty();
    }

    [Fact]
    public void MissingLogin_IsReported()
    {
        var config = AuthenticatedConfig();
        config.SpotifyRefreshToken = string.Empty;

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.Contains("authentication required"));
    }

    [Theory]
    [InlineData(SongSource.LocalSpotify)]
    [InlineData(SongSource.LocalAnyPlayer)]
    public void Defaults_AreValidInLocalModes(SongSource source)
    {
        var config = AuthenticatedConfig([.. ActivityConfig.GetDefaults()]);
        config.SongSource = source;
        config.ActiveConfigId = config.ActivityConfigs[0].Id;

        ConfigValidator.Validate(config, out var errors).Should().BeTrue();
    }

    [Theory]
    [InlineData(SongSource.LocalSpotify)]
    [InlineData(SongSource.LocalAnyPlayer)]
    public void LocalModes_NeedNoSpotifyLogin(SongSource source)
    {
        var config = AuthenticatedConfig([.. ActivityConfig.GetDefaults()]);
        config.SpotifyClientId = string.Empty;
        config.SpotifyRefreshToken = string.Empty;
        config.SongSource = source;

        ConfigValidator.Validate(config, out var errors).Should().BeTrue();
    }

    [Fact]
    public void SpotifyOnlyFieldInActiveTemplate_IsReportedOnlyInLocalModes()
    {
        var release = new ActivityConfig { Name = "Release", TitleTemplate = "{{ Activity.Name }} {{ Activity.Album.ReleaseDate }}" };
        var config = AuthenticatedConfig(release);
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
        var config = AuthenticatedConfig(new ActivityConfig { Name = "Release", TitleTemplate = "{{ Activity.Album.ReleaseDate }}" });
        config.SongSource = SongSource.LocalSpotify;

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.StartsWith("'Release': uses Album.ReleaseDate."));
    }

    [Fact]
    public void DeletingTheLastConfigThenAddingOne_LeavesNoStaleActiveConfig()
    {
        var only = new ActivityConfig { Name = "Only", TitleTemplate = "x" };
        var config = AuthenticatedConfig(only);
        config.ActiveConfigId = only.Id;

        config.RemoveConfig(only);
        config.AddConfigs([new ActivityConfig { Name = "New", TitleTemplate = "x" }]);

        ConfigValidator.Validate(config, out var errors).Should().BeTrue();
    }

    [Fact]
    public void CoverArt_IsReportedInEveryMode()
    {
        var config = AuthenticatedConfig(new ActivityConfig { Name = "Art", TitleTemplate = "{{ Activity.Album.Images[0].Url }}" });

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.StartsWith("'Art': Cover art"));
    }

    [Fact]
    public void BrokenTitleTemplate_IsReported()
    {
        var config = AuthenticatedConfig(new ActivityConfig { Name = "Broken", TitleTemplate = "{{ if }}" });

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.StartsWith("'Broken': Invalid title template syntax"));
    }

    [Fact]
    public void ColourOutsideTheNormalizedRange_IsReported()
    {
        var config = AuthenticatedConfig(new ActivityConfig { Name = "Loud", TitleTemplate = "x", Color = new System.Numerics.Vector3(2, 0, 0) });

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.Contains("Color values must be between 0 and 1"));
    }
}
