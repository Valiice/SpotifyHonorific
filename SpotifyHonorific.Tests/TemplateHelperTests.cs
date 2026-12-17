using FluentAssertions;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Utils;

namespace SpotifyHonorific.Tests;

public class TemplateHelperIsTimeDependentTests
{
    [Theory]
    [InlineData("♪{{ Activity.Name | string.truncate 28 }}♪", false)]
    [InlineData("{{ if (Context.SecsElapsed % 30) < 10 }}A{{ else }}B{{ end }}", true)]
    [InlineData("", false)]
    [InlineData("{{ Activity.ProgressMs // 1000 }}", true)]
    [InlineData("{{ Activity.Name }} in context", false)]
    public void IsTimeDependent_OnlyForContextOrProgress(string template, bool expected)
    {
        TemplateHelper.IsTimeDependent(new ActivityConfig { TitleTemplate = template }).Should().Be(expected);
    }
}
