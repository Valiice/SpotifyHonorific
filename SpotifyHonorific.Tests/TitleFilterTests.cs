using Dalamud.Plugin.Services;
using FluentAssertions;
using NSubstitute;
using Scriban;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;

namespace SpotifyHonorific.Tests;

public class TitleFilterTests
{
    private static bool Passes(string filter, object track)
        => TitleRenderingService.PassesFilter(Template.Parse(filter), track);

    [Fact]
    public void NoFilter_Passes()
    {
        TitleRenderingService.PassesFilter(null, new { }).Should().BeTrue();
    }

    [Fact]
    public void TrueFilter_Passes()
    {
        Passes("{{ true }}", new { }).Should().BeTrue();
    }

    [Fact]
    public void FalseFilter_HidesTheTitle()
    {
        Passes("{{ false }}", new { }).Should().BeFalse();
    }

    [Fact]
    public void BrokenFilter_StillShowsTheTitle()
    {
        Passes("{{ !! invalid !! }}", new { }).Should().BeTrue();
    }

    [Fact]
    public void NonBooleanOutput_StillShowsTheTitle()
    {
        Passes("{{ 'yes' }}", new { }).Should().BeTrue();
    }

    [Theory]
    [InlineData("Never Gonna Give You Up", true)]
    [InlineData("Something Else", false)]
    public void TrackNameCondition_DecidesTheResult(string name, bool expected)
    {
        Passes("""{{ Activity.Name == "Never Gonna Give You Up" }}""", new { Name = name }).Should().Be(expected);
    }

    [Fact]
    public void BlankFilterOnConfig_Passes()
    {
        var service = new TitleRenderingService(new TemplateCache(Substitute.For<IPluginLog>()), Substitute.For<IPluginLog>(), Substitute.For<IChatGui>());

        service.PassesFilter(new ActivityConfig { FilterTemplate = "  " }, new { }).Should().BeTrue();
    }
}
