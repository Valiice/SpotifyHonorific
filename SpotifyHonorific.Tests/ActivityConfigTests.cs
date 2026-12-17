using FluentAssertions;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Gradient;
using System.Numerics;

namespace SpotifyHonorific.Tests;

public class ActivityConfigTests
{
    [Fact]
    public void ActivityConfig_Clone_ShouldCreateDeepCopy()
    {
        var original = new ActivityConfig
        {
            Name = "Test Config",
            TitleTemplate = "♪ {{ Activity.Name }} ♪",
            IsPrefix = true,
            Color = new Vector3(1.0f, 0.5f, 0.0f),
            Glow = new Vector3(0.0f, 1.0f, 0.0f),
            GradientColourSet = 2,
            GradientAnimationStyle = GradientAnimationStyle.Wave,
            Color3 = new Vector3(1f, 0f, 1f)
        };

        var clone = original.Clone();

        clone.Should().NotBeSameAs(original);
        clone.Should().BeEquivalentTo(original);
    }

    [Fact]
    public void ActivityConfig_GetDefaults_ShouldContainSpotifyConfig()
    {
        var defaults = ActivityConfig.GetDefaults();

        var spotifyConfig = defaults.FirstOrDefault(c => c.Name.Contains("Spotify"));
        spotifyConfig.Should().NotBeNull();
        spotifyConfig.TitleTemplate.Should().NotBeEmpty();
    }

    [Fact]
    public void ExportThenImport_KeepsEverySettingButGetsANewId()
    {
        var original = new ActivityConfig
        {
            Name = "Shared",
            TitleTemplate = "♪{{ Activity.Name }}♪",
            IsPrefix = true,
            Glow = new Vector3(0.5f, 0.25f, 1f),
            GradientColourSet = 2,
            GradientAnimationStyle = GradientAnimationStyle.Pulse,
        };

        ActivityConfig.TryImportFromJson(original.ExportToJson(), out var imported, out _).Should().BeTrue();

        imported.Should().BeEquivalentTo(original, options => options.Excluding(c => c.Id));
        imported!.Id.Should().NotBe(original.Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    public void TryImportFromJson_BadInput_FailsWithAReason(string json)
    {
        ActivityConfig.TryImportFromJson(json, out var config, out var error).Should().BeFalse();

        config.Should().BeNull();
        error.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void TryImportFromJson_OldConfigWithFilterTemplate_StillImports()
    {
        var imported = ActivityConfig.TryImportFromJson("""{"Name":"Old","FilterTemplate":"{{ true }}","TitleTemplate":"x"}""", out var config, out _);

        imported.Should().BeTrue();
        config!.TitleTemplate.Should().Be("x");
    }

    [Fact]
    public void TryImportFromJson_NullTextFields_BecomeEmpty()
    {
        ActivityConfig.TryImportFromJson("""{"Name":null,"TitleTemplate":null}""", out var config, out _).Should().BeTrue();

        config!.Name.Should().BeEmpty();
        config.TitleTemplate.Should().BeEmpty();
    }

    [Fact]
    public void DisplayName_GivesBlankNamesOneLabel()
    {
        var config = new ActivityConfig { Name = "  " };

        config.DisplayName().Should().Be("(Blank)");
        new ActivityConfig { Name = "Mine" }.DisplayName().Should().Be("Mine");
    }

    [Fact]
    public void TryImportFromJson_LegacyRainbowMode_BecomesPrideRainbowGradient()
    {
        ActivityConfig.TryImportFromJson("""{"RainbowMode":true,"GradientColourSet":null}""", out var config, out _);

        config!.GradientColourSet.Should().Be(GradientPresets.PRIDE_RAINBOW);
        config.GradientAnimationStyle.Should().Be(GradientAnimationStyle.Wave);
        config.ExportToJson().Should().NotContain("RainbowMode");
    }

    [Fact]
    public void TryImportFromJson_LegacyRainbowMode_KeepsAnExistingGradient()
    {
        ActivityConfig.TryImportFromJson("""{"RainbowMode":true,"GradientColourSet":3,"GradientAnimationStyle":0}""", out var config, out _);

        config!.GradientColourSet.Should().Be(3);
        config.GradientAnimationStyle.Should().Be(GradientAnimationStyle.Pulse);
    }

}
