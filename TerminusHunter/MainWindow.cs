using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;

namespace TerminusHunter;

public sealed class MainWindow : Window
{
    private readonly Plugin plugin;
    private readonly Configuration config;

    public MainWindow(Plugin plugin) : base("Terminus Hunter###TerminusHunterMain")
    {
        this.plugin = plugin;
        config = plugin.Config;
        Size = new Vector2(340, 320);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var enabled = config.Enabled;
        if (ImGui.Checkbox("Mark hunting-log targets", ref enabled))
        {
            config.Enabled = enabled;
            config.Save();
            plugin.Redraw();
        }

        ImGui.TextDisabled(config.HuntMarker > 0
            ? $"Hunt marker {config.HuntMarker}"
            : "Hunt marker not seen yet -- stand near a target of the class you are on");

        var tint = config.MarkerTint;
        if (ImGui.ColorEdit3("Other-class marker", ref tint, ImGuiColorEditFlags.NoInputs))
        {
            config.MarkerTint = tint;
            config.Save();
        }

        ImGui.Separator();
        DrawNearby();

        ImGui.Separator();
        ImGui.TextDisabled($"{plugin.HuntingLog.TargetCount} distinct target mobs known");

        DrawProgress();
    }

    /// <summary>What is owed and in range now. The client only knows about actors
    /// near the player, so an empty list means nothing is nearby rather than
    /// nothing is in the zone.</summary>
    private void DrawNearby()
    {
        var sightings = Nearby.Owed(plugin.HuntingLog);
        if (sightings.Count == 0)
        {
            ImGui.TextDisabled("Nothing owed in range");
            return;
        }

        foreach (var sighting in sightings)
        {
            var count = sighting.Count > 1 ? $" x{sighting.Count}" : "";
            if (ImGui.Selectable($"{sighting.Distance,4:F0}y  {sighting.Name}{count}  [{sighting.Classes}]"))
                Plugin.Targets.Target = sighting.Nearest;
        }
    }

    private void DrawProgress()
    {
        var sheet = Plugin.DataManager.GetExcelSheet<ClassJob>();

        foreach (var (classJob, rank, touched) in plugin.HuntingLog.Standing())
        {
            var job = sheet.GetRowOrDefault(classJob);
            var name = job is null ? $"#{classJob}" : job.Value.Abbreviation.ExtractText();
            if (name.Length == 0) name = $"#{classJob}";

            ImGui.Text($"{name,-6} rank {rank + 1}   {touched}/10 entries touched");
        }
    }
}
