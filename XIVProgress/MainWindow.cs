using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace XIVProgress;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Accent = new(0.95f, 0.55f, 0.20f, 1f);
    private static readonly Vector4 Green = new(0.35f, 0.80f, 0.45f, 1f);
    private static readonly Vector4 Grey = new(0.61f, 0.64f, 0.69f, 1f);
    private static readonly Vector4 BadgeBg = new(0.18f, 0.19f, 0.21f, 1f);
    private static readonly Vector4 TitleBg = new(0.10f, 0.10f, 0.10f, 1f);
    private static readonly Vector4 Transparent = new(0f, 0f, 0f, 0f);
    private static readonly Vector4 HeaderHover = new(0.88f, 0.88f, 0.88f, 0.06f);
    private static readonly Vector4 HeaderActive = new(0.88f, 0.88f, 0.88f, 0.09f);

    private readonly Plugin plugin;
    private readonly Configuration config;
    private ImRaii.ColorDisposable? titleColors;

    public MainWindow(Plugin plugin) : base($"XIVProgress v{plugin.Version}###XIVProgressMain")
    {
        this.plugin = plugin;
        config = plugin.Config;

        // Sized by the user, not by the content: RECENT holds arbitrary chat
        // text, so auto-resize made the window jump width on every new line.
        // Dalamud scales these by GlobalScale, so pass raw units.
        Size = new Vector2(320, 340);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(240, 140),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };

        TitleBarButtons.Add(new TitleBarButton
        {
            Icon = FontAwesomeIcon.Cog,
            IconOffset = new Vector2(1.5f, 1),
            Click = _ => plugin.ToggleConfigUi(),
            ShowTooltip = () => ImGui.SetTooltip("Settings"),
        });
    }

    /// <summary>
    /// Repaints the title bar, which the Dalamud style leaves red. Pushed here
    /// rather than in Draw() because the title bar is painted by Begin(), which
    /// has already run by the time Draw() is called.
    /// </summary>
    public override void PreDraw() => titleColors = ImRaii
        .PushColor(ImGuiCol.TitleBg, TitleBg)
        .Push(ImGuiCol.TitleBgActive, TitleBg)
        .Push(ImGuiCol.TitleBgCollapsed, TitleBg);

    public override void PostDraw() => titleColors?.Dispose();

    public override void Draw()
    {
        var s = plugin.Status;

        DrawTitleBarStatus();

        if (s.LoggedIn)
        {
            ImGui.Text(s.Name);
            ImGui.SameLine();
            Badge(s.Job, Accent);
            ImGui.SameLine();
            Badge($"Lv {s.Level}", Accent);
        }
        else
        {
            ImGui.TextDisabled("Not logged in");
        }

        ImGui.Spacing();
        Badge($"{s.Snapshots} snapshots", Grey);
        ImGui.SameLine();
        Badge($"{s.Chats} chat", Grey);

        ImGui.Spacing();
        using (ImRaii.PushColor(ImGuiCol.PlotHistogram, config.Recording ? Accent : Grey))
            ImGui.ProgressBar(s.SinceSnapshotFraction, new Vector2(-1, 3), string.Empty);
        ImGui.TextDisabled(s.LastSnapshot is null ? "no snapshot yet" : $"last {s.LastSnapshot}");

        ImGui.Separator();

        if (Toggle(config.Recording ? "Pause" : "Record", config.Recording))
        {
            config.Recording = !config.Recording;
            config.Save();
        }
        ImGui.SameLine();
        if (ImGui.Button("Snapshot")) plugin.SnapshotNow("manual");
        ImGui.SameLine();
        if (ImGui.Button("Folder")) plugin.OpenLogFolder();

        if (SectionHeader("RECENT"))
        {
            if (plugin.Recent.Count == 0)
                ImGui.TextDisabled("nothing yet");
            foreach (var line in plugin.Recent)
                ImGui.TextDisabled(line);
        }
    }

    /// <summary>
    /// Draws the recording pill into the title bar, beside the window name.
    /// Dalamud's Window exposes no title-bar content hook -- TitleBarButtons is
    /// icon-only -- so this paints onto the title bar directly, which needs the
    /// clip rect widened because Draw() runs clipped to the content region.
    /// </summary>
    private void DrawTitleBarStatus()
    {
        var live = config.Recording;
        var color = ImGui.GetColorU32(live ? Green : Grey);
        var label = live ? "Recording" : "Paused";

        var style = ImGui.GetStyle();
        var scale = ImGuiHelpers.GlobalScale;
        var pad = new Vector2(7, 2) * scale;
        var radius = 3.5f * scale;
        var gap = 5 * scale;

        var size = new Vector2(
            pad.X * 2 + radius * 2 + gap + ImGui.CalcTextSize(label).X,
            ImGui.GetFontSize() + pad.Y * 2);

        var titleWidth = ImGui.CalcTextSize(WindowName.Split("###")[0]).X;
        var titleHeight = ImGui.GetFontSize() + style.FramePadding.Y * 2;
        var pos = ImGui.GetWindowPos() + new Vector2(
            style.FramePadding.X + titleWidth + style.ItemSpacing.X,
            (titleHeight - size.Y) * 0.5f);

        var dl = ImGui.GetWindowDrawList();
        dl.PushClipRectFullScreen();
        dl.AddRectFilled(pos, pos + size, ImGui.GetColorU32(BadgeBg), size.Y * 0.5f);
        dl.AddCircleFilled(pos + new Vector2(pad.X + radius, size.Y * 0.5f), radius, color);
        dl.AddText(pos + new Vector2(pad.X + radius * 2 + gap, pad.Y), color, label);
        dl.PopClipRect();
    }

    /// <summary>A collapsible section header. The grey bar is the Header colour
    /// rather than the framing, so CollapsingHeader gives the taller row without
    /// it. Only FramePadding.Y is overridden, leaving the label's indent alone.</summary>
    private static bool SectionHeader(string label)
    {
        var style = ImGui.GetStyle();
        using var padding = ImRaii.PushStyle(ImGuiStyleVar.FramePadding,
            new Vector2(style.FramePadding.X, 4 * ImGuiHelpers.GlobalScale));
        using var colors = ImRaii
            .PushColor(ImGuiCol.Header, Transparent)
            .Push(ImGuiCol.HeaderHovered, HeaderHover)
            .Push(ImGuiCol.HeaderActive, HeaderActive)
            .Push(ImGuiCol.Text, Grey);

        return ImGui.CollapsingHeader(label);
    }

    /// <summary>A rounded, non-interactive tag. Drawn rather than built from a
    /// button so it has no hover or click affordance to mislead.</summary>
    private static void Badge(string label, Vector4 text)
    {
        var pad = new Vector2(6, 2) * ImGuiHelpers.GlobalScale;
        var size = ImGui.CalcTextSize(label) + pad * 2;
        var pos = ImGui.GetCursorScreenPos();

        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(pos, pos + size, ImGui.GetColorU32(BadgeBg), size.Y * 0.5f);
        dl.AddText(pos + pad, ImGui.GetColorU32(text), label);
        ImGui.Dummy(size);
    }

    private static bool Toggle(string label, bool active)
    {
        using var accent = ImRaii.PushColor(ImGuiCol.Button, Accent, active);
        return ImGui.Button(label);
    }
}
