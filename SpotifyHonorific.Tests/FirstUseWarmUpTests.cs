using Dalamud.Plugin.Services;
using FluentAssertions;
using NSubstitute;
using SpotifyHonorific.Activities;
using SpotifyHonorific.Core;
using SpotifyHonorific.Updaters;
using SpotifyHonorific.Windows;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;

namespace SpotifyHonorific.Tests;

public class FirstUseWarmUpTests
{
    private const string AlwaysTooSlow = "{{ for i in 1..1000 }}{{ \"aaaaaaaaaaaaaaaaa!\" | regex.match \"^(a+)+$\" }}{{ end }}";

    private readonly IPluginLog _pluginLog = Substitute.For<IPluginLog>();
    private readonly IChatGui _chatGui = Substitute.For<IChatGui>();

    [Theory]
    [InlineData(typeof(ConfigWindow), "Draw")]
    [InlineData(typeof(Updater), "OnFrameworkUpdate")]
    public void Run_CompilesMethodsBeforeTheirFirstUse(Type type, string methodName)
    {
        var context = new AssemblyLoadContext("fresh plugin copy", isCollectible: true);
        var plugin = context.LoadFromAssemblyPath(typeof(FirstUseWarmUp).Assembly.Location);
        var run = plugin.GetType(typeof(FirstUseWarmUp).FullName!)!.GetMethod(nameof(FirstUseWarmUp.Run))!;
        var method = plugin.GetType(type.FullName!)!.GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;

        run.Invoke(null, [null, _pluginLog, _chatGui]);

        var compiledBefore = JitInfo.GetCompiledMethodCount(currentThread: true);
        RuntimeHelpers.PrepareMethod(method.MethodHandle);
        JitInfo.GetCompiledMethodCount(currentThread: true).Should().Be(compiledBefore);
        context.Unload();
    }

    [Fact]
    public void Run_DefaultTemplate_HasNothingToReport()
    {
        FirstUseWarmUp.Run(ActivityConfig.GetDefaults()[0], _pluginLog, _chatGui);

        _pluginLog.ReceivedCalls().Should().BeEmpty();
        _chatGui.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData("{{ if }}")]
    [InlineData("{{ Activity.Name | string.truncate }}")]
    [InlineData(AlwaysTooSlow)]
    public void Run_FailingTemplate_StopsAfterOneDebugLine(string template)
    {
        FirstUseWarmUp.Run(new ActivityConfig { TitleTemplate = template }, _pluginLog, _chatGui);

        _pluginLog.ReceivedCalls().Should().ContainSingle().Which.GetMethodInfo().Name.Should().Be(nameof(IPluginLog.Debug));
        _chatGui.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public void CompilableMethods_LeaveOutNativeImports()
    {
        FirstUseWarmUp.CompilableMethods().Should().NotContain(method => method.Attributes.HasFlag(MethodAttributes.PinvokeImpl));
    }
}
