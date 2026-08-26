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

        DrawFilter();
        DrawKinds();
    }

    /// <summary>What gets written, as one JSON Path. The same expression queries
    /// the finished file, so what is typed here is worth learning once.</summary>
    private void DrawFilter()
    {
        ImGui.Spacing();
        if (!ImGui.CollapsingHeader("FILTER")) return;

        var source = plugin.Filter.Source;
        ImGui.SetNextItemWidth(-1);
        if (ImGui.InputTextWithHint("##filter", "empty keeps everything", ref source))
            plugin.SetFilter(source);

        if (plugin.Filter.Error is { } error) ImGui.TextColored(Theme.Red, error);
        else ImGui.TextDisabled("$[?@.kind=='chat' && @.data.type>=41]");

        foreach (var (label, path) in Filter.Presets)
        {
            if (ImGui.SmallButton(label)) plugin.SetFilter(path);
            ImGui.SameLine();
        }
        ImGui.NewLine();
    }

    /// <summary>Every kind and what it has produced this session. The roster comes
    /// from GameEvents.Kinds, so a kind that has never fired still shows -- which
    /// is what distinguishes broken from merely quiet -- and anything unlisted is
    /// appended once it does. Counts rise whether or not the filter kept the
    /// record, which is how a noisy kind gives itself away.</summary>
    private void DrawKinds()
    {
        ImGui.Spacing();
        if (!ImGui.CollapsingHeader("EVENTS")) return;

        foreach (var kind in GameEvents.Kinds.Concat(plugin.Seen.Keys.Except(GameEvents.Kinds)))
        {
            var count = plugin.Seen.GetValueOrDefault(kind);
            if (count == 0) ImGui.TextDisabled(kind);
            else ImGui.Text($"{kind}  {count}");
        }
    }
}
