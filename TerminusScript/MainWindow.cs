using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace TerminusScript;

public sealed class MainWindow : Window
{
    private static readonly Vector4 Warning = new(1f, 0.5f, 0.4f, 1f);

    private readonly Plugin plugin;
    private readonly Dictionary<string, string> drafts = [];
    private readonly Dictionary<string, string> opened = [];
    private readonly HashSet<string> changedOnDisk = [];
    private string newName = "";
    private string actionSearch = "";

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
                if (ImGui.Checkbox("Live", ref live)) scripts.SetLive(entry, live);
                if (ImGui.IsItemHovered())
                    ImGui.SetTooltip("Off, every action is a dry run written to your chat log. On, the script's actions happen:\n"
                        + "motion-only emotes, Rain Check, targeting and letting go of an enemy, the allowed openers, dismounting.");

                ImGui.TextUnformatted($"Permissions (at most {read.ActsPerMinute} actions a minute):");
                if (read.Permissions.Count == 0) ImGui.TextDisabled("  none: this script only reads and logs");
                foreach (var (permission, reason) in read.Permissions)
                {
                    var granted = settings.Granted.Contains(permission);
                    if (ImGui.Checkbox($"{permission}: {reason}", ref granted)) scripts.SetGranted(entry, permission, granted);
                }

                DrawSettings(scripts, entry, read, settings);

                if (entry.Runtime is { DroppedEvents: > 0 } runtime) ImGui.TextDisabled($"{runtime.DroppedEvents} events dropped");
            }

            DrawEditor(scripts, entry);

            List<string> logs;
            lock (entry.Logs) logs = entry.Logs.TakeLast(20).ToList();
            foreach (var line in logs) ImGui.TextDisabled(line);
        }

        ImGui.PopID();
    }

    /// <summary>The script's <c>meta.settings</c>, each drawn for its type; a sound plays when picked, as the game's
    /// own sound options do, since the 16 chat sounds have only numbers for names. A typed value is taken once the field is
    /// left, as TerminusNav's set name is, so the script restarts once per edit, not per keystroke.</summary>
    private void DrawSettings(Scripts scripts, Scripts.Entry entry, Meta meta, ScriptSettings stored)
    {
        if (meta.Settings.Count == 0) return;
        ImGui.TextUnformatted("Settings:");
        var values = Setting.Resolve(meta.Settings, stored.Values);
        foreach (var setting in meta.Settings)
        {
            var value = values[setting.Key]!;
            var label = $"{setting.Label}##setting-{setting.Key}";
            ImGui.SetNextItemWidth(160f);
            switch (setting.Type)
            {
                case "bool":
                    var on = value.GetValue<bool>();
                    if (ImGui.Checkbox(label, ref on)) scripts.SetValue(entry, setting.Key, on);
                    break;
                case "number" when setting.Whole:
                    var count = (int)value.GetValue<double>();
                    ImGui.InputInt(label, ref count);
                    if (ImGui.IsItemDeactivatedAfterEdit()) scripts.SetValue(entry, setting.Key, Clamp(setting, count));
                    break;
                case "number":
                    var number = value.GetValue<double>();
                    ImGui.InputDouble(label, ref number);
                    if (ImGui.IsItemDeactivatedAfterEdit()) scripts.SetValue(entry, setting.Key, Clamp(setting, number));
                    break;
                case "text":
                    var text = value.GetValue<string>();
                    ImGui.InputText(label, ref text, 256);
                    if (ImGui.IsItemDeactivatedAfterEdit()) scripts.SetValue(entry, setting.Key, text);
                    break;
                case "choice":
                    var chosen = value.GetValue<string>();
                    if (ImGui.BeginCombo(label, chosen))
                    {
                        foreach (var choice in setting.Choices!)
                            if (ImGui.Selectable(choice, choice == chosen) && choice != chosen) scripts.SetValue(entry, setting.Key, choice);
                        ImGui.EndCombo();
                    }

                    break;
                case "sound":
                    var sound = (int)value.GetValue<double>();
                    if (ImGui.BeginCombo(label, $"Sound {sound}"))
                    {
                        for (var each = 1; each <= Setting.Sounds; each++)
                            if (ImGui.Selectable($"Sound {each}", each == sound))
                            {
                                UIGlobals.PlayChatSoundEffect((uint)each);
                                if (each != sound) scripts.SetValue(entry, setting.Key, each);
                            }

                        ImGui.EndCombo();
                    }

                    if (setting.Description.Length > 0 && ImGui.IsItemHovered()) ImGui.SetTooltip(setting.Description);
                    ImGui.SameLine();
                    if (ImGui.SmallButton($"▶##play-{setting.Key}")) UIGlobals.PlayChatSoundEffect((uint)sound);
                    if (ImGui.IsItemHovered()) ImGui.SetTooltip($"Play sound {sound}");
                    continue;
                case "action":
                    if (ImGui.TreeNode(label))
                    {
                        if (setting.Description.Length > 0) ImGui.TextDisabled(setting.Description);
                        DrawPicks(scripts, entry, setting, (System.Text.Json.Nodes.JsonObject)value);
                        ImGui.TreePop();
                    }

                    continue;
            }

            var tip = setting.Description.Length > 0 ? setting.Description : "";
            if (setting is { Type: "number" } && (setting.Min is not null || setting.Max is not null))
                tip += $"{(tip.Length > 0 ? "\n" : "")}{setting.Min?.ToString() ?? "…"} to {setting.Max?.ToString() ?? "…"}";
            if (tip.Length > 0 && ImGui.IsItemHovered()) ImGui.SetTooltip(tip);
        }

        if (stored.Values.Count > 0 && ImGui.SmallButton("Reset to defaults")) scripts.ResetValues(entry);
    }

    private const float IconSize = 22f;

    /// <summary>An action per job: the job's icon and name, then a list of the job's candidates (<see cref="Jobs.Candidates"/>)
    /// with their icons and names in the client's language, searched by name as ReAction, TPie and the OtterGui combos do,
    /// icons drawn on each row as TPie draws them.</summary>
    private void DrawPicks(Scripts scripts, Scripts.Entry entry, Setting setting, System.Text.Json.Nodes.JsonObject picks)
    {
        if (!ImGui.BeginTable("##picks", 3, ImGuiTableFlags.SizingFixedFit)) return;
        ImGui.TableSetupColumn("##icon", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("##job", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("##action", ImGuiTableColumnFlags.WidthStretch);
        foreach (var job in Jobs.All)
        {
            ImGui.PushID(job.Key);
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            Icon(job.Icon);
            ImGui.TableNextColumn();
            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(job.Name);
            ImGui.TableNextColumn();
            var candidates = Jobs.Candidates(job.Key);
            var picked = picks[job.Key] is { } id ? candidates.FirstOrDefault(choice => choice.Id == (uint)id.GetValue<double>()) : null;

            ImGui.SetNextItemWidth(200f);
            if (ImGui.BeginCombo("##pick", picked?.Name ?? "none", ImGuiComboFlags.HeightLarge))
            {
                if (ImGui.IsWindowAppearing())
                {
                    actionSearch = "";
                    ImGui.SetKeyboardFocusHere();
                }

                ImGui.InputTextWithHint("##search", "search", ref actionSearch, 64);
                if (ImGui.Selectable("none", picked is null) && picked is not null)
                {
                    var without = (System.Text.Json.Nodes.JsonObject)picks.DeepClone();
                    without.Remove(job.Key);
                    scripts.SetValue(entry, setting.Key, without);
                }

                foreach (var choice in candidates.Where(choice => choice.Name.Contains(actionSearch, StringComparison.CurrentCultureIgnoreCase)))
                {
                    if (ImGui.Selectable($"##{choice.Id}", choice.Id == picked?.Id, ImGuiSelectableFlags.None, new Vector2(0, IconSize))
                        && choice.Id != picked?.Id)
                    {
                        var with = (System.Text.Json.Nodes.JsonObject)picks.DeepClone();
                        with[job.Key] = choice.Id;
                        scripts.SetValue(entry, setting.Key, with);
                    }

                    ImGui.SameLine(ImGui.GetStyle().ItemSpacing.X);
                    Icon(choice.Icon);
                    ImGui.SameLine();
                    ImGui.TextUnformatted($"{choice.Name}  ");
                    ImGui.SameLine();
                    ImGui.TextDisabled($"Lv {choice.Level}");
                }

                ImGui.EndCombo();
            }

            if (picked is not null)
            {
                ImGui.SameLine();
                Icon(picked.Icon);
            }

            ImGui.PopID();
        }

        ImGui.EndTable();
    }

    private static void Icon(uint icon) =>
        ImGui.Image(Plugin.Textures.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrEmpty().Handle, new Vector2(IconSize));

    private static double Clamp(Setting setting, double number) =>
        Math.Clamp(setting.Whole ? Math.Round(number) : number, setting.Min ?? double.MinValue, setting.Max ?? double.MaxValue);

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
