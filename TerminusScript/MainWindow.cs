using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using FFXIVClientStructs.FFXIV.Client.UI;

namespace TerminusScript;

/// <summary>/tscript, laid out as Henchman's window is: the scripts listed on the left, each switched on or off in one
/// click, and the one picked on the right, its settings, permissions, log and code under tabs.</summary>
public sealed class MainWindow : Window
{
    private static readonly Vector4 Warning = new(1f, 0.5f, 0.4f, 1f);
    private static readonly Vector4 Running = new(0.4f, 0.85f, 0.4f, 1f);
    private static readonly Vector4 Waiting = new(0.95f, 0.8f, 0.3f, 1f);
    private static readonly Vector4 Off = new(0.5f, 0.5f, 0.5f, 1f);
    private const float ListWidth = 230f;

    private readonly Plugin plugin;
    private readonly Dictionary<string, string> drafts = [];
    private readonly Dictionary<string, string> opened = [];
    private readonly HashSet<string> changedOnDisk = [];
    private string newName = "";
    private string actionSearch = "";
    private string? selected;

    public MainWindow(Plugin plugin) : base("Terminus Script###TerminusScriptMain")
    {
        this.plugin = plugin;
        Size = new Vector2(760, 480);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var scripts = plugin.Scripts;
        var all = scripts.All;
        if (selected is null || all.All(entry => entry.File != selected)) selected = all.FirstOrDefault()?.File;

        if (ImGui.BeginChild("##list", new Vector2(ListWidth, 0), true))
            DrawList(scripts, all);
        ImGui.EndChild();

        ImGui.SameLine();
        if (ImGui.BeginChild("##detail", Vector2.Zero, false))
        {
            if (all.FirstOrDefault(entry => entry.File == selected) is { } entry) DrawScript(scripts, entry);
            else ImGui.TextDisabled($"No scripts. Put .js files in {Scripts.Folder} and reload, or make a new one.");
        }

        ImGui.EndChild();
    }

    /// <summary>The switch for every script, the folder buttons, a row per script and the new-script box.</summary>
    private void DrawList(Scripts scripts, IReadOnlyList<Scripts.Entry> all)
    {
        var on = !plugin.Config.Stopped;
        if (ImGui.Checkbox("Scripts on", ref on)) scripts.SetStopped(!on);
        Tip(on ? "Untick to stop every script at once" : "Every script is stopped; tick to start the enabled ones again");
        ImGui.SameLine();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + ImGui.GetContentRegionAvail().X - 2 * ImGui.GetFrameHeight() - ImGui.GetStyle().ItemSpacing.X);
        if (ImGuiComponents.IconButton("##reload", FontAwesomeIcon.Sync)) scripts.Reload();
        Tip("Read the scripts folder again");
        ImGui.SameLine();
        if (ImGuiComponents.IconButton("##folder", FontAwesomeIcon.FolderOpen)) ImGui.SetClipboardText(Scripts.Folder);
        Tip($"Copy the scripts folder path:\n{Scripts.Folder}");
        ImGui.Separator();

        var footer = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;
        if (ImGui.BeginChild("##rows", new Vector2(0, -footer), false))
            foreach (var entry in all) DrawRow(scripts, entry);
        ImGui.EndChild();

        ImGui.Separator();
        var add = ImGui.GetFrameHeight();
        ImGui.SetNextItemWidth(ImGui.GetContentRegionAvail().X - add - ImGui.GetStyle().ItemSpacing.X);
        var typed = ImGui.InputTextWithHint("##new", "new script name", ref newName, 64, ImGuiInputTextFlags.EnterReturnsTrue);
        ImGui.SameLine();
        if ((ImGuiComponents.IconButton("##create", FontAwesomeIcon.Plus) || typed) && scripts.Create(newName.Trim()) is { } created)
        {
            drafts[created.File] = opened[created.File] = created.Source!;
            selected = created.File;
            newName = "";
        }

        Tip("Make a new script from a template, off until you enable it");
    }

    /// <summary>One script: its switch, a dot for what it is doing, its name, and LIVE when its actions happen.</summary>
    private void DrawRow(Scripts scripts, Scripts.Entry entry)
    {
        using var id = ImRaii.PushId(entry.File);
        var settings = scripts.Settings(entry);
        var enabled = settings.Enabled && !settings.DisabledForFailures;
        if (entry.Meta is null) ImGui.BeginDisabled();
        if (ImGui.Checkbox("##enabled", ref enabled)) scripts.SetEnabled(entry, enabled);
        if (entry.Meta is null) ImGui.EndDisabled();
        Tip(enabled ? "Enabled; untick to turn it off" : "Off; tick to enable it");

        ImGui.SameLine();
        var (colour, state) = Status(entry, settings);
        Dot(colour);
        Tip(state);

        ImGui.SameLine();
        var live = settings.Live ? "LIVE" : "";
        var liveWidth = live.Length > 0 ? ImGui.CalcTextSize(live).X + ImGui.GetStyle().ItemSpacing.X : 0;
        var name = entry.Meta?.Name ?? entry.File;
        if (ImGui.Selectable(name, selected == entry.File, ImGuiSelectableFlags.None,
                new Vector2(ImGui.GetContentRegionAvail().X - liveWidth, ImGui.GetFrameHeight())))
            selected = entry.File;
        Tip($"{entry.File}.js: {state}");
        if (live.Length > 0)
        {
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(Warning, live);
            Tip("Its actions happen; not a dry run");
        }
    }

    private (Vector4 Colour, string State) Status(Scripts.Entry entry, ScriptSettings settings) =>
        entry.Problem is not null ? (Warning, "does not load: " + entry.Problem)
        : entry.Runtime is not null ? (Running, "running")
        : settings.DisabledForFailures ? (Warning, "disabled after failures; tick to enable it again")
        : !settings.Enabled ? (Off, "off")
        : plugin.Config.Stopped ? (Waiting, "enabled, but every script is stopped")
        : (Waiting, "enabled, not running (no character logged in?)");

    /// <summary>A status dot as TerminusLogger draws its own, centred on a frame-high line.</summary>
    private static void Dot(Vector4 colour)
    {
        var size = ImGui.GetFrameHeight();
        var at = ImGui.GetCursorScreenPos();
        ImGui.Dummy(new Vector2(size * 0.5f, size));
        ImGui.GetWindowDrawList().AddCircleFilled(at + new Vector2(size * 0.25f, size * 0.5f), size * 0.2f, ImGui.GetColorU32(colour));
    }

    private static void Tip(string text)
    {
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(text);
    }

    /// <summary>The script picked in the list: its name, state and description, its two switches, then tabs.</summary>
    private void DrawScript(Scripts scripts, Scripts.Entry entry)
    {
        using var id = ImRaii.PushId(entry.File);
        var settings = scripts.Settings(entry);
        var (colour, state) = Status(entry, settings);
        ImGui.TextUnformatted(entry.Meta?.Name ?? entry.File);
        ImGui.SameLine();
        ImGui.TextDisabled($"{entry.File}.js");
        ImGui.SameLine();
        ImGui.TextColored(colour, entry.Problem is not null ? "does not load" : state);

        if (entry.Problem is { } problem) ImGui.TextColored(Warning, problem);
        if (entry.Meta is { } read)
        {
            if (read.Description.Length > 0) ImGui.TextWrapped(read.Description);

            var enabled = settings.Enabled && !settings.DisabledForFailures;
            if (ImGui.Checkbox("Enabled", ref enabled)) scripts.SetEnabled(entry, enabled);
            ImGui.SameLine();
            var live = settings.Live;
            if (ImGui.Checkbox("Live", ref live)) scripts.SetLive(entry, live);
            Tip("Off, every action is a dry run written to your chat log. On, the script's actions happen:\n"
                + "motion-only emotes, Rain Check, targeting and letting go of an enemy, the picked attacks, dismounting.");
            ImGui.SameLine();
            ImGui.TextDisabled(live ? "actions happen" : "dry run: actions only go to your chat log");
        }

        ImGui.Spacing();
        if (!ImGui.BeginTabBar("##tabs")) return;
        if (entry.Meta is { } meta)
        {
            if (ImGui.BeginTabItem("Settings"))
            {
                if (ImGui.BeginChild("##settings", Vector2.Zero, false))
                {
                    if (meta.Settings.Count == 0) ImGui.TextDisabled("This script has no settings.");
                    else DrawSettings(scripts, entry, meta, settings);
                }

                ImGui.EndChild();
                ImGui.EndTabItem();
            }

            if (ImGui.BeginTabItem($"Permissions ({settings.Granted.Count(meta.Permissions.ContainsKey)}/{meta.Permissions.Count})###permissions"))
            {
                ImGui.TextDisabled($"At most {meta.ActsPerMinute} actions a minute.");
                if (meta.Permissions.Count == 0) ImGui.TextDisabled("None asked: this script only reads and logs.");
                foreach (var (permission, reason) in meta.Permissions)
                {
                    var granted = settings.Granted.Contains(permission);
                    if (ImGui.Checkbox($"{permission}##grant", ref granted)) scripts.SetGranted(entry, permission, granted);
                    ImGui.SameLine();
                    ImGui.TextWrapped(reason);
                }

                ImGui.EndTabItem();
            }
        }

        if (ImGui.BeginTabItem("Log"))
        {
            DrawLog(entry);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Code"))
        {
            if (!drafts.ContainsKey(entry.File)) Open(entry);
            DrawEditor(scripts, entry);
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    /// <summary>The script's log, newest at the bottom, kept scrolled down unless the player scrolled up.</summary>
    private static void DrawLog(Scripts.Entry entry)
    {
        if (entry.Runtime is { DroppedEvents: > 0 } runtime) ImGui.TextColored(Warning, $"{runtime.DroppedEvents} events dropped");
        List<string> logs;
        lock (entry.Logs) logs = entry.Logs.ToList();
        if (ImGui.BeginChild("##log", Vector2.Zero, true))
        {
            if (logs.Count == 0) ImGui.TextDisabled("Nothing logged since the plugin started.");
            foreach (var line in logs) ImGui.TextWrapped(line);
            if (ImGui.GetScrollY() >= ImGui.GetScrollMaxY()) ImGui.SetScrollHereY(1f);
        }

        ImGui.EndChild();
    }

    /// <summary>The script's <c>meta.settings</c>, each drawn for its type; a sound plays when picked, as the game's
    /// own sound options do, since the 16 chat sounds have only numbers for names. A typed value is taken once the field is
    /// left, as TerminusNav's set name is, so the script restarts once per edit, not per keystroke.</summary>
    private void DrawSettings(Scripts scripts, Scripts.Entry entry, Meta meta, ScriptSettings stored)
    {
        if (meta.Settings.Count == 0) return;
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
        if (!drafts.TryGetValue(entry.File, out var draft)) return;

        if (ImGui.InputTextMultiline("##source", ref draft, 64 * 1024, new Vector2(-1, -ImGui.GetFrameHeightWithSpacing() * (changedOnDisk.Contains(entry.File) ? 2 : 1)),
                ImGuiInputTextFlags.AllowTabInput))
            drafts[entry.File] = draft;

        var changed = draft != opened[entry.File];
        if (!changed) ImGui.BeginDisabled();
        if (ImGui.SmallButton("Save"))
        {
            if (scripts.Save(entry, draft, opened[entry.File])) opened[entry.File] = draft;
            else changedOnDisk.Add(entry.File);
        }

        if (!changed) ImGui.EndDisabled();
        ImGui.SameLine();
        if (ImGui.SmallButton("Revert")) Open(entry);
        Tip("Load the file from disk again, dropping any edit here");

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
