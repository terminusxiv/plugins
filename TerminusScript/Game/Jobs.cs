using System.Collections.Concurrent;
using System.Reflection;
using Dalamud.Game;
using Lumina.Excel.Sheets;

namespace TerminusScript;

/// <summary>Jobs and the actions a player can pick for them in an <c>action</c> setting. A job is known by its English
/// abbreviation (PLD, BST…) whatever the client's language, so scripts and stored settings mean the same job
/// everywhere; names are shown in the client's language.</summary>
public static class Jobs
{
    public sealed record Job(uint RowId, string Key, string Name, uint Icon);

    public sealed record Choice(uint Id, string Name, uint Icon, byte Level);

    private static IReadOnlyList<Job>? all;
    private static readonly ConcurrentDictionary<string, IReadOnlyList<Choice>> candidates = new();

    /// <summary>The English abbreviation of a class or job row, e.g. WAR on a French client too.</summary>
    public static string? Key(uint classJob) =>
        Plugin.DataManager.GetExcelSheet<ClassJob>(ClientLanguage.English).TryGetRow(classJob, out var row) ? row.Abbreviation.ExtractText() : null;

    /// <summary>The 23 combat jobs, Blue Mage and Beastmaster included: the ClassJob rows with a JobIndex, in its order.
    /// The icon is the job's own, 62100 plus its row (inferred from the icon numbering; checked in the window).</summary>
    public static IReadOnlyList<Job> All => all ??= Plugin.Sheet<ClassJob>()
        .Where(row => row.JobIndex > 0)
        .OrderBy(row => row.JobIndex)
        .Select(row => new Job(row.RowId, Key(row.RowId) ?? "", row.Abbreviation.ExtractText(), 62100 + row.RowId))
        .ToList();

    /// <summary>What a player may pick for a job: its player actions that can target an enemy, PvP aside, lowest level
    /// first. Barely filtered on purpose: Provoke, gap closers and area attacks are there too, and the player chooses.
    /// Duplicate rows with the same name and icon are shown once.</summary>
    public static IReadOnlyList<Choice> Candidates(string key) => candidates.GetOrAdd(key, job =>
    {
        var column = typeof(ClassJobCategory).GetProperty(job, BindingFlags.Public | BindingFlags.Instance);
        if (column?.PropertyType != typeof(bool)) return [];
        return Plugin.Sheet<Lumina.Excel.Sheets.Action>()
            .Where(row => row is { IsPlayerAction: true, CanTargetHostile: true, IsPvP: false }
                && row.ClassJobCategory.ValueNullable is { } category && column.GetValue(category) is true)
            .Select(row => new Choice(row.RowId, row.Name.ExtractText(), row.Icon, row.ClassJobLevel))
            .Where(choice => choice.Name.Length > 0)
            .DistinctBy(choice => (choice.Name, choice.Icon))
            .OrderBy(choice => choice.Level).ThenBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    });

    public static bool Allowed(uint action, string key) => Candidates(key).Any(choice => choice.Id == action);

    /// <summary>The actions a script may use on an enemy: what the player left picked in its <c>action</c> settings,
    /// each still a candidate for the job it was picked for.</summary>
    public static IReadOnlySet<uint> Picked(IEnumerable<Setting> settings, System.Text.Json.Nodes.JsonObject values)
    {
        var picked = new HashSet<uint>();
        foreach (var setting in settings.Where(setting => setting.Type == "action"))
            if (values[setting.Key] is System.Text.Json.Nodes.JsonObject picks)
                foreach (var (job, id) in picks)
                    if (id is not null && (uint)id.GetValue<double>() is var action && Allowed(action, job))
                        picked.Add(action);
        return picked;
    }
}
