using FluentAssertions;
using NSubstitute;
using Dalamud.Plugin;
using SpotifyHonorific;
using SpotifyHonorific.Activities;

namespace SpotifyHonorific.Tests;

public class ConfigListTests
{
    private static Config TwoConfigs(out ActivityConfig first, out ActivityConfig second)
    {
        first = new ActivityConfig { Name = "First" };
        second = new ActivityConfig { Name = "Second" };
        return new Config([first, second]) { ActiveConfigId = second.Id };
    }

    [Fact]
    public void RemovingTheActiveConfig_MakesTheFirstRemainingActive()
    {
        var config = TwoConfigs(out var first, out var second);

        config.RemoveConfig(second);

        config.ActiveConfigId.Should().Be(first.Id);
    }

    [Fact]
    public void RemovingTheLastConfig_ClearsTheActiveId()
    {
        var only = new ActivityConfig();
        var config = new Config([only]) { ActiveConfigId = only.Id };

        config.RemoveConfig(only);

        config.ActiveConfigId.Should().BeEmpty();
    }

    [Fact]
    public void RemovingAnotherConfig_KeepsTheActiveOne()
    {
        var config = TwoConfigs(out var first, out var second);

        config.RemoveConfig(first);

        config.ActiveConfigId.Should().Be(second.Id);
    }

    [Fact]
    public void RemoveAll_ClearsTheActiveId()
    {
        var config = TwoConfigs(out _, out _);

        config.RemoveAllConfigs();

        config.ActivityConfigs.Should().BeEmpty();
        config.ActiveConfigId.Should().BeEmpty();
    }

    [Fact]
    public void AddingToAnEmptyList_MakesTheFirstAddedActive()
    {
        var config = new Config();
        var defaults = ActivityConfig.GetDefaults();

        config.AddConfigs(defaults);

        config.ActiveConfigId.Should().Be(defaults[0].Id);
    }

    [Fact]
    public void Adding_RepairsAStaleActiveId()
    {
        var config = new Config { ActiveConfigId = "gone" };
        var added = new ActivityConfig();

        config.AddConfigs([added]);

        config.ActiveConfigId.Should().Be(added.Id);
    }

    [Fact]
    public void Adding_KeepsAValidActiveId()
    {
        var config = TwoConfigs(out _, out var second);

        config.AddConfigs(ActivityConfig.GetDefaults());

        config.ActiveConfigId.Should().Be(second.Id);
        config.ActivityConfigs.Should().HaveCount(4);
    }

    [Fact]
    public void Replace_KeepsThePositionAndTheActiveConfig()
    {
        var config = TwoConfigs(out var first, out var second);
        var replacement = new ActivityConfig { Id = second.Id, Name = "Imported" };

        config.ReplaceConfig(second, replacement);

        config.ActivityConfigs.Should().Equal(first, replacement);
        config.ActiveConfigId.Should().Be(second.Id);
    }

    [Fact]
    public void Swap_ExchangesTwoConfigs()
    {
        var config = TwoConfigs(out var first, out var second);

        config.SwapConfigs(0, 1);

        config.ActivityConfigs.Should().Equal(second, first);
    }
}

public class ConfigRevisionTests
{
    [Fact]
    public void Save_IncrementsRevision()
    {
        var mockInterface = Substitute.For<IDalamudPluginInterface>();
        var config = new Config();
        config.Initialize(mockInterface);

        var before = config.Revision;
        config.Save();
        config.Save();

        config.Revision.Should().Be(before + 2);
    }

}
