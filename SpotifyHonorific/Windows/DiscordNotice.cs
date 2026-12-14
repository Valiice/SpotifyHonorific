using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Utility;

namespace SpotifyHonorific.Windows;

internal static class DiscordNotice
{
    public static void Draw(Config config, string title, string body, string joinLabel, float width, bool markNew)
    {
        bool joined, dismissed;
        using (new Theme.Panel(Theme.Discord, Theme.Discord with { W = 0.1f }, width))
        {
            ImGui.TextColored(Theme.Bright, title);
            if (markNew)
            {
                ImGui.SameLine();
                Theme.Pill("NEW", Theme.Discord);
            }

            ImGui.TextColored(Theme.Muted, body);
            ImGuiHelpers.ScaledDummy(2);
            joined = Theme.DiscordButton(joinLabel);
            ImGui.SameLine();
            using var colors = Theme.ControlColors();
            using var style = Theme.ControlStyle();
            dismissed = ImGui.Button("Dismiss");
        }

        if (joined)
            Util.OpenLink(Theme.DiscordLink);
        if (!joined && !dismissed)
            return;

        config.DiscordNoticeDismissed = true;
        config.Save();
        Diagnostics.Event(joined ? "discord notice: joined" : "discord notice: dismissed");
    }
}
