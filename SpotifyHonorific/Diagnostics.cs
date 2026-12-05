using System;
using System.IO;
using System.Threading;

namespace SpotifyHonorific;

internal static class Diagnostics
{
    private const long MaxBytes = 5 * 1024 * 1024;

    private static readonly Lock Gate = new();

    public static bool Enabled { get; set; }

    // Own file because dalamud.log stops at its size cap until the next game start.
    public static string TracePath => Path.Combine(Plugin.PluginInterface.ConfigDirectory.FullName, "trace.log");

    public static void Start(bool enabled)
    {
        Enabled = enabled;
        try
        {
            if (File.Exists(TracePath) && new FileInfo(TracePath).Length > MaxBytes)
                File.Move(TracePath, Path.ChangeExtension(TracePath, ".old.log"), overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Plugin.PluginLog.Warning(e, "Could not rotate the SpotifyHonorific trace");
        }

        var plugin = Plugin.PluginInterface;
        Event($"loaded v{plugin.Manifest.AssemblyVersion} dev={plugin.IsDev}");
    }

    public static void Event(string what)
    {
        if (!Enabled)
            return;

        try
        {
            lock (Gate)
                File.AppendAllText(TracePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {what}{Environment.NewLine}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Plugin.PluginLog.Warning(e, "Could not write the SpotifyHonorific trace");
        }
    }

    public static void Changed(ref string last, string now)
    {
        if (now == last)
            return;
        last = now;
        Event(now);
    }

    public static void Error(Exception e, string where)
    {
        Plugin.PluginLog.Error(e, "{Where}", where);
        Event($"error in {where}: {e}");
    }
}
