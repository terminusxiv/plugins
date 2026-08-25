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

    /// <summary>What gets written, one row per kind. The roster comes from
    /// GameEvents.Kinds so a kind can be unticked before it has ever fired, with
    /// anything unlisted appended once it does. The count rises whether or not
    /// the kind is written, which is how a noisy one gives itself away.</summary>
    private void DrawKinds()
    {
        ImGui.Spacing();
        if (!ImGui.CollapsingHeader("EVENTS")) return;

        foreach (var kind in GameEvents.Kinds.Concat(plugin.Seen.Keys.Except(GameEvents.Kinds)))
        {
            var write = !config.MutedKinds.Contains(kind);
            if (ImGui.Checkbox(kind, ref write))
            {
                if (write) config.MutedKinds.Remove(kind);
                else config.MutedKinds.Add(kind);
                config.Save();
            }

            if (plugin.Seen.TryGetValue(kind, out var count))
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"{count}");
            }
        }
    }
}
