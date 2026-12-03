using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;

namespace TerminusScript;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Warning = new(1f, 0.5f, 0.4f, 1f);

    private readonly Plugin plugin;
    private readonly Dictionary<string, string> drafts = [];
    private readonly Dictionary<string, string> opened = [];
    private readonly HashSet<string> changedOnDisk = [];
    private string newName = "";

    public MainWindow(Plugin plugin) : base("Terminus Script###TerminusScriptMain")
    {
        this.plugin = plugin;
        Size = new Vector2(520, 460);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var scripts = plugin.Scripts;
        var stopped = plugin.Config.Stopped;
        if (stopped)
        {
            ImGui.TextColored(Warning, "Every script is stopped.");
            ImGui.SameLine();
            if (ImGui.SmallButton("Resume")) scripts.SetStopped(false);
        }
        else if (ImGui.SmallButton("Stop every script"))
            scripts.SetStopped(true);

        ImGui.SameLine();
        if (ImGui.SmallButton("Reload scripts")) scripts.Reload();
        ImGui.SameLine();
        if (ImGui.SmallButton("Copy scripts folder path")) ImGui.SetClipboardText(Scripts.Folder);

        ImGui.SetNextItemWidth(160);
        ImGui.InputTextWithHint("##new", "new script name", ref newName, 64);
        ImGui.SameLine();
        if (ImGui.SmallButton("New script") && scripts.Create(newName.Trim()) is { } created)
        {
            drafts[created.File] = opened[created.File] = created.Source!;
            newName = "";
        }

        ImGui.TextDisabled("Game actions are dry runs, written to your chat log, unless a script is live.");
        ImGui.Separator();

        var all = scripts.All;
        if (all.Count == 0) ImGui.TextDisabled($"No scripts. Put .js files in {Scripts.Folder} and reload.");
        foreach (var entry in all) DrawScript(scripts, entry);
    }

    private void DrawScript(Scripts scripts, Scripts.Entry entry)
    {
        ImGui.PushID(entry.File);
        var settings = scripts.Settings(entry);
        var title = entry.Meta is { } meta ? $"{meta.Name} ({entry.File}.js)" : $"{entry.File}.js";
        var state = entry.Runtime is not null ? "running" : settings.DisabledForFailures ? "disabled after failures" : settings.Enabled ? "enabled" : "off";
        if (ImGui.CollapsingHeader($"{title} — {state}###{entry.File}"))
        {
            if (entry.Problem is { } problem)
                ImGui.TextColored(Warning, problem);
            else if (entry.Meta is { } read)
            {
                if (read.Description.Length > 0) ImGui.TextWrapped(read.Description);

                var enabled = settings.Enabled && !settings.DisabledForFailures;
                if (ImGui.Checkbox("Enabled", ref enabled)) scripts.SetEnabled(entry, enabled);
                ImGui.SameLine();
                var live = settings.Live;
                if (ImGui.Checkbox("Live (motion-only emotes, no target)", ref live)) scripts.SetLive(entry, live);

                ImGui.TextUnformatted($"Permissions (at most {read.ActsPerMinute} actions a minute):");
                if (read.Permissions.Count == 0) ImGui.TextDisabled("  none: this script only reads and logs");
                foreach (var (permission, reason) in read.Permissions)
                {
                    var granted = settings.Granted.Contains(permission);
                    if (ImGui.Checkbox($"{permission}: {reason}", ref granted)) scripts.SetGranted(entry, permission, granted);
                }

                if (entry.Runtime is { DroppedEvents: > 0 } runtime) ImGui.TextDisabled($"{runtime.DroppedEvents} events dropped");
            }

            DrawEditor(scripts, entry);

            List<string> logs;
            lock (entry.Logs) logs = entry.Logs.TakeLast(20).ToList();
            foreach (var line in logs) ImGui.TextDisabled(line);
        }

        ImGui.PopID();
    }

    private void DrawEditor(Scripts scripts, Scripts.Entry entry)
    {
        if (!drafts.TryGetValue(entry.File, out var draft))
        {
            if (ImGui.SmallButton("Edit")) Open(entry);
            return;
        }

        if (ImGui.InputTextMultiline("##source", ref draft, 64 * 1024, new Vector2(-1, ImGui.GetTextLineHeight() * 20),
                ImGuiInputTextFlags.AllowTabInput))
            drafts[entry.File] = draft;

        var changed = draft != opened[entry.File];
        if (!changed) ImGui.BeginDisabled();
        if (ImGui.SmallButton("Save"))
        {
            if (scripts.Save(entry, draft, opened[entry.File])) opened[entry.File] = draft;
            else changedOnDisk.Add(entry.File);
        }

        ImGui.SameLine();
        if (ImGui.SmallButton("Revert")) Open(entry);
        if (!changed) ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.SmallButton("Close"))
        {
            drafts.Remove(entry.File);
            changedOnDisk.Remove(entry.File);
        }

        if (changedOnDisk.Contains(entry.File))
            ImGui.TextColored(Warning, "Not saved: the file changed on disk since you opened it. Revert loads it, losing this edit.");
        else if (changed)
        {
            ImGui.SameLine();
            ImGui.TextDisabled("unsaved");
        }
    }

    private void Open(Scripts.Entry entry)
    {
        drafts[entry.File] = opened[entry.File] = Scripts.OnDisk(entry);
        changedOnDisk.Remove(entry.File);
    }
}
