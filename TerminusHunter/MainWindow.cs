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
        var sightings = Nearby.InRange(plugin.HuntingLog);
        if (sightings.Count == 0)
        {
            ImGui.TextDisabled("Nothing owed in range");
            return;
        }

        var canWalk = Travel.Available;

        if (!ImGui.BeginTable("nearby", 4, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.RowBg)) return;

        ImGui.TableSetupColumn("##distance");
        ImGui.TableSetupColumn("##name", ImGuiTableColumnFlags.WidthStretch);
        ImGui.TableSetupColumn("##classes");
        ImGui.TableSetupColumn("##actions");

        foreach (var sighting in sightings)
        {
            ImGui.PushID(sighting.Name);
            ImGui.TableNextRow();

            ImGui.TableNextColumn();
            ImGui.TextDisabled($"{sighting.Distance,3:F0}y");

            ImGui.TableNextColumn();
            ImGui.Text(sighting.Count > 1 ? $"{sighting.Name}  x{sighting.Count}" : sighting.Name);

            // The classes that still owe the kill double as the way to go and
            // fill it, since switching is the whole reason for knowing.
            ImGui.TableNextColumn();
            var first = true;
            foreach (var owed in sighting.Classes)
            {
                if (!first) ImGui.SameLine(0, 2);
                first = false;

                // Already on it, so there is nothing to switch to -- a Warrior
                // is on the Marauder log and the button would be a no-op.
                if (owed.Current)
                {
                    ImGui.Text(owed.Label);
                    Hint("The class you are on");
                    continue;
                }

                if (owed.Gearset < 0)
                {
                    ImGui.TextDisabled(owed.Label);
                    Hint(owed.Tooltip);
                    continue;
                }

                if (ImGui.SmallButton(owed.Label)) Jobs.Equip(owed.Gearset);
                Hint(owed.Tooltip);
            }

            ImGui.TableNextColumn();
            if (ImGui.SmallButton("Target")) Plugin.Targets.Target = sighting.Nearest;

            if (!canWalk) { ImGui.PopID(); continue; }

            ImGui.SameLine(0, 2);
            if (ImGui.SmallButton("Walk")) Travel.To(sighting.Nearest.Position);
            ImGui.PopID();
        }

        ImGui.EndTable();

        if (!canWalk) return;
        if (ImGui.SmallButton("Stop walking")) Travel.Stop();
    }

    private static void Hint(string text)
    {
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(text);
    }

    private void DrawProgress()
    {
        var sheet = Plugin.DataManager.GetExcelSheet<ClassJob>();

        foreach (var (classJob, rank, touched) in plugin.HuntingLog.Standing())
        {
            // Two of the three company logs belong to someone else, so only the
            // player's is worth a line.
            if (classJob >= 100)
            {
                if (!Companies.IsOurs(classJob)) continue;

                ImGui.Text($"{Companies.Name(classJob)}   rank {rank + 1}   {touched}/10 entries touched");
                continue;
            }

            var job = sheet.GetRowOrDefault(classJob);
            var name = job is null ? $"#{classJob}" : job.Value.Abbreviation.ExtractText();
            if (name.Length == 0) name = $"#{classJob}";

            ImGui.Text($"{name,-6} rank {rank + 1}   {touched}/10 entries touched");
        }
    }
}
