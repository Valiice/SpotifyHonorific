using Dalamud.Plugin.Services;

namespace SpotifyHonorific.Core;

// Dalamud's ChatGui queue is not thread-safe, so every print goes through the framework thread.
public class ChatNotifier(IChatGui chatGui, IFramework framework)
{
    public void Print(string message)
        => _ = framework.RunOnFrameworkThread(() => chatGui.Print(message));

    public void PrintError(string message)
        => _ = framework.RunOnFrameworkThread(() => chatGui.PrintError(message));
}
