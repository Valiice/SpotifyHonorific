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

    [Fact]
    public void BrokenTitleTemplate_IsReported()
    {
        var config = AuthenticatedConfig(new ActivityConfig { Name = "Broken", TitleTemplate = "{{ if }}" });

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.StartsWith("'Broken': Invalid title template syntax"));
    }

    [Fact]
    public void BrokenFilterTemplate_IsReported()
    {
        var config = AuthenticatedConfig(new ActivityConfig { Name = "Filter", TitleTemplate = "x", FilterTemplate = "{{ if }}" });

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.StartsWith("'Filter': Invalid filter template syntax"));
    }

    [Fact]
    public void ColourOutsideTheNormalizedRange_IsReported()
    {
        var config = AuthenticatedConfig(new ActivityConfig { Name = "Loud", TitleTemplate = "x", Color = new System.Numerics.Vector3(2, 0, 0) });

        ConfigValidator.Validate(config, out var errors);

        errors.Should().ContainSingle(e => e.Contains("Color values must be between 0 and 1"));
    }
}
