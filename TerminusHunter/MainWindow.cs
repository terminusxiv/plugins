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

        ImGui.Separator();
        ImGui.TextDisabled($"{plugin.HuntingLog.TargetCount} distinct target mobs known");

        DrawProgress();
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
