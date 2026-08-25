using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace TerminusLogger;

public sealed class ConfigWindow : Window
{
    private readonly Plugin plugin;
    private readonly Configuration config;
    private ImRaii.ColorDisposable? theme;

    public ConfigWindow(Plugin plugin) : base("Terminus Logger settings###TerminusLoggerConfig")
    {
        this.plugin = plugin;
        config = plugin.Config;
        Size = new Vector2(300, 0);
        SizeCondition = ImGuiCond.Always;
        Flags = ImGuiWindowFlags.NoResize | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.AlwaysAutoResize;
    }

    public override void PreDraw() => theme = Theme.Push();

    public override void PostDraw() => theme?.Dispose();

    public override void Draw()
    {
        var recording = config.Recording;
        if (ImGui.Checkbox("Record", ref recording))
            plugin.SetRecording(recording);

        var chat = config.CaptureChat;
        if (ImGui.Checkbox("Capture chat", ref chat))
        {
            config.CaptureChat = chat;
            config.Save();
        }
        ImGui.SameLine();
        ImGui.TextDisabled("(?)");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Off records only snapshots — far smaller files.");

        var showDtr = config.ShowDtr;
        if (ImGui.Checkbox("Server info bar", ref showDtr))
        {
            config.ShowDtr = showDtr;
            config.Save();
        }

        var minutes = config.SnapshotMinutes;
        ImGui.SetNextItemWidth(120);
        if (ImGui.SliderInt("Snapshot every", ref minutes, 1, 30, "%d min"))
        {
            config.SnapshotMinutes = minutes;
            config.Save();
        }

        DrawKinds();
    }

    /// <summary>The event kinds this session has actually produced, discovered as
    /// they arrive rather than listed here, so the list is what this character
    /// really generates. The count keeps rising while a kind is unticked, which
    /// is how a noisy one gives itself away without being written.</summary>
    private void DrawKinds()
    {
        if (plugin.Seen.Count == 0) return;

        ImGui.Spacing();
        if (!ImGui.CollapsingHeader($"EVENTS ({plugin.Seen.Count})")) return;

        foreach (var (kind, count) in plugin.Seen.OrderBy(k => k.Key))
        {
            var write = !config.MutedKinds.Contains(kind);
            if (ImGui.Checkbox(kind, ref write))
            {
                if (write) config.MutedKinds.Remove(kind);
                else config.MutedKinds.Add(kind);
                config.Save();
            }

            ImGui.SameLine();
            ImGui.TextDisabled($"{count}");
        }
    }
}
