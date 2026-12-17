using Dalamud.Plugin;
using FluentAssertions;
using Newtonsoft.Json;
using NSubstitute;
using SpotifyHonorific.Activities;

namespace SpotifyHonorific.Tests;

public class ActiveConfigIdTests
{
    private const string LegacyJson = """
        {
          "ActiveConfigName": "Second",
          "ActivityConfigs": [
            { "Name": "First", "TitleTemplate": "a" },
            { "Name": "Second", "TitleTemplate": "b" }
          ]
        }
        """;

    [Fact]
    public void LegacyActiveConfigName_MigratesToThatConfigsId()
    {
        var config = JsonConvert.DeserializeObject<Config>(LegacyJson)!;

        config.ActiveConfigId.Should().Be(config.ActivityConfigs[1].Id);
    }

    [Fact]
    public void LegacyActiveConfigName_ThatMatchesNothing_LeavesActiveIdEmpty()
    {
        var config = JsonConvert.DeserializeObject<Config>(LegacyJson.Replace("\"ActiveConfigName\": \"Second\"", "\"ActiveConfigName\": \"Gone\""))!;

        config.ActiveConfigId.Should().BeEmpty();
    }

    [Fact]
    public void SavedConfig_KeepsIdsAndDropsTheLegacyName()
    {
        var config = JsonConvert.DeserializeObject<Config>(LegacyJson)!;

        var json = JsonConvert.SerializeObject(config);
        var reloaded = JsonConvert.DeserializeObject<Config>(json)!;

        json.Should().NotContain("ActiveConfigName");
        reloaded.ActiveConfigId.Should().Be(config.ActiveConfigId);
        reloaded.ActivityConfigs[1].Id.Should().Be(config.ActivityConfigs[1].Id);
    }

    [Fact]
    public void RenamingTheActiveConfig_KeepsItActive()
    {
        var config = new Config([new() { Name = "First" }, new() { Name = "Second" }]);
        config.ActiveConfigId = config.ActivityConfigs[1].Id;

        config.ActivityConfigs[1].Name = "Renamed";

        config.ActiveConfig().Should().BeSameAs(config.ActivityConfigs[1]);
    }

    [Fact]
    public void SameNamedConfigs_AreToldApartInAnyOrder()
    {
        var first = new ActivityConfig { Name = "Spotify" };
        var second = new ActivityConfig { Name = "Spotify" };

        new Config([first, second]) { ActiveConfigId = second.Id }.ActiveConfig().Should().BeSameAs(second);
        new Config([second, first]) { ActiveConfigId = second.Id }.ActiveConfig().Should().BeSameAs(second);
        new Config([first, second]) { ActiveConfigId = second.Id }.ActiveConfigIndex().Should().Be(1);
    }

    [Fact]
    public void Defaults_GetFreshIdsOnEveryCall()
    {
        var ids = ActivityConfig.GetDefaults().Concat(ActivityConfig.GetDefaults()).Select(c => c.Id);

        ids.Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void ExportedJson_LeavesTheIdOut()
    {
        var config = new ActivityConfig { Name = "Shared" };

        var json = config.ExportToJson();

        json.Should().NotContain(config.Id).And.NotContain("\"Id\"");
        json.Should().Contain("\"Name\": \"Shared\"");
    }

    [Theory]
    [InlineData("")]
    [InlineData("deleted-config-id")]
    public void Initialize_PointsAMissingActiveIdAtTheFirstConfig(string savedId)
    {
        var config = JsonConvert.DeserializeObject<Config>(LegacyJson)!;
        config.ActiveConfigId = savedId;

        config.Initialize(Substitute.For<IDalamudPluginInterface>());

        config.ActiveConfigId.Should().Be(config.ActivityConfigs[0].Id);
    }
}
