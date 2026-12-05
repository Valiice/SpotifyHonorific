using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using System.Numerics;

namespace SpotifyHonorific.Windows;

public class NearbyListeningWindow : Window
{
    private const string Title = "NEARBY LISTENING";
    private const string CloseHint = "Hide. /spotifyhonorific nearby brings it back.";
    private static readonly string CloseIcon = FontAwesomeIcon.Times.ToIconString();

    private readonly NearbyListeningView _view;

    public NearbyListeningWindow(NearbyListeningView view) : base("Nearby Listening##nearbyListeningWindow", Theme.PanelFlags)
    {
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 220),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };
        Size = new Vector2(520, 320);
        SizeCondition = ImGuiCond.FirstUseEver;

        _view = view;
    }

    public override void PreDraw() => Theme.PushWindow();

    public override void PostDraw() => Theme.PopWindow();

    public override void Draw()
    {
        using var colors = Theme.PanelColors();
        using var style = Theme.PanelStyle();

        DrawHeader();

        using var body = ImRaii.Child("nearbyBody");
        _view.Draw();
    }

    private void DrawHeader()
    {
        ImGui.TextColored(Theme.Muted, Title);

        float closeWidth;
        using (ImRaii.PushFont(UiBuilder.IconFont))
            closeWidth = ImGui.CalcTextSize(CloseIcon).X + (ImGui.GetStyle().FramePadding.X * 2);

        ImGui.SameLine(ImGui.GetContentRegionMax().X - closeWidth);
        if (Theme.HeaderButton(CloseIcon, CloseHint))
            IsOpen = false;
    }
}
