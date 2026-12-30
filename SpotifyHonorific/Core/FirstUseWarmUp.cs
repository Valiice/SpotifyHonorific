using Dalamud.Plugin.Services;
using SpotifyHonorific.Activities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace SpotifyHonorific.Core;

internal static class FirstUseWarmUp
{
    private const BindingFlags DeclaredMembers =
        BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public static void Run(ActivityConfig? activityConfig, IPluginLog pluginLog, IChatGui chatGui)
    {
        if (activityConfig != null) Try(() => TitleRenderingService.WarmUp(activityConfig, pluginLog, chatGui), pluginLog);
        Try(RecordNearbyTitle, pluginLog);
        Try(() => CompileMethods(pluginLog), pluginLog);
    }

    private static void Try(Action step, IPluginLog pluginLog)
    {
        try
        {
            step();
        }
        catch (Exception e)
        {
            pluginLog.Debug(e, "Warm-up step failed");
        }
    }

    private static void RecordNearbyTitle()
    {
        HonorificTitleReader.TryExtractCustomTitle("{\"Title\":\"Warm up\"}", out var title);
        var player = new NearbyPlayerId("Warm up", 0);
        new NearbyTitleHistory().Upsert(player, title, DateTime.UtcNow);
        var recentTitles = new RecentTitleCache();
        recentTitles.Record(player, title, DateTime.UtcNow);
        recentTitles.DescribeSong(player, DateTime.UtcNow);
    }

    private static void CompileMethods(IPluginLog pluginLog)
    {
        foreach (var method in CompilableMethods())
        {
            Try(() => RuntimeHelpers.PrepareMethod(method.MethodHandle), pluginLog);
        }
    }

    // Preparing a DllImport loads its library, and some imports only exist under Wine. Those have no body.
    internal static IEnumerable<MethodBase> CompilableMethods()
        => typeof(FirstUseWarmUp).Assembly.GetTypes()
            .SelectMany(type => type.GetMembers(DeclaredMembers))
            .OfType<MethodBase>()
            .Where(method => !method.ContainsGenericParameters && method.GetMethodBody() != null);
}
