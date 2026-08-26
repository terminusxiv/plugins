using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace TerminusLogger;

/// <summary>
/// One palette for every window. Pushed from PreDraw rather than Draw so it
/// reaches the parts of the window Dalamud paints itself: the title bar, which
/// Begin() draws, and the title bar buttons, which are drawn after Draw() but
/// before End() and take their hover from ImGuiCol.Button.
/// </summary>
internal static class Theme
{
    /// <summary>Orange, for anything the plugin owns and the user acts on.</summary>
    public static readonly Vector4 Accent = new(0.95f, 0.55f, 0.20f, 1f);
    public static readonly Vector4 Green = new(0.35f, 0.80f, 0.45f, 1f);
    public static readonly Vector4 Red = new(0.90f, 0.40f, 0.38f, 1f);
    public static readonly Vector4 Muted = new(0.61f, 0.64f, 0.69f, 1f);

    /// <summary>Chip fill, the one surface drawn by hand rather than by ImGui.</summary>
    public static readonly Vector4 Chip = new(0.18f, 0.19f, 0.21f, 1f);

    /// <summary>Transparent, and two white washes for hover and press. Alpha
    /// rather than fixed greys so the lift is the same over any surface.</summary>
    public static readonly Vector4 Clear = new(0f, 0f, 0f, 0f);
    public static readonly Vector4 Hover = new(0.88f, 0.88f, 0.88f, 0.06f);
    public static readonly Vector4 Press = new(0.88f, 0.88f, 0.88f, 0.09f);

    private static readonly Vector4 Panel = new(0.082f, 0.082f, 0.082f, 0.96f);
    private static readonly Vector4 Bar = new(0.10f, 0.10f, 0.10f, 1f);
    private static readonly Vector4 Sunken = new(0.075f, 0.075f, 0.075f, 1f);
    private static readonly Vector4 Raised = new(0.22f, 0.22f, 0.22f, 1f);
    private static readonly Vector4 RaisedHover = new(0.28f, 0.28f, 0.28f, 1f);
    private static readonly Vector4 RaisedPress = new(0.34f, 0.34f, 0.34f, 1f);
    private static readonly Vector4 Edge = new(0.25f, 0.25f, 0.25f, 1f);
    private static readonly Vector4 Faint = new(0.46f, 0.48f, 0.52f, 1f);

    public static ImRaii.ColorDisposable Push() => ImRaii
        .PushColor(ImGuiCol.WindowBg, Panel)
        .Push(ImGuiCol.PopupBg, Panel)
        .Push(ImGuiCol.TitleBg, Bar)
        .Push(ImGuiCol.TitleBgActive, Bar)
        .Push(ImGuiCol.TitleBgCollapsed, Bar)
        .Push(ImGuiCol.Border, Edge)
        .Push(ImGuiCol.Separator, Edge)
        .Push(ImGuiCol.FrameBg, Sunken)
        .Push(ImGuiCol.FrameBgHovered, Raised)
        .Push(ImGuiCol.FrameBgActive, RaisedHover)
        .Push(ImGuiCol.Button, Raised)
        .Push(ImGuiCol.ButtonHovered, RaisedHover)
        .Push(ImGuiCol.ButtonActive, RaisedPress)
        .Push(ImGuiCol.Header, Clear)
        .Push(ImGuiCol.HeaderHovered, Hover)
        .Push(ImGuiCol.HeaderActive, Press)
        .Push(ImGuiCol.CheckMark, Accent)
        .Push(ImGuiCol.SliderGrab, Accent)
        .Push(ImGuiCol.SliderGrabActive, Accent)
        .Push(ImGuiCol.ScrollbarBg, Clear)
        .Push(ImGuiCol.ScrollbarGrab, Raised)
        .Push(ImGuiCol.ScrollbarGrabHovered, RaisedHover)
        .Push(ImGuiCol.ScrollbarGrabActive, RaisedPress)
        .Push(ImGuiCol.TextDisabled, Faint);
}
