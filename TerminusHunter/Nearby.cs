using System.Numerics;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Lumina.Excel.Sheets;

namespace TerminusHunter;

/// <summary>One owed target that is actually on screen right now.</summary>
public readonly record struct Sighting(string Name, string Classes, float Distance, int Count, IGameObject Nearest);

/// <summary>
/// What is around you, from the object table only.
///
/// The client is told about actors near the player rather than the whole zone,
/// so this is a view of what is in range and never a census of the map. That
/// limit is why it reports nothing rather than guessing: a mob absent from the
/// table may still be fifty yards away behind a hill.
///
/// Instances are grouped by name, because a field of twenty funguars is one
/// decision, not twenty.
/// </summary>
public static class Nearby
{
    public static List<Sighting> Owed(HuntingLog log)
    {
        var sightings = new List<Sighting>();

        var player = Plugin.Objects.LocalPlayer;
        if (player is null) return sightings;

        var seen = new Dictionary<string, (float Distance, int Count, IGameObject Nearest, List<Target> Wanting)>();

        foreach (var obj in Plugin.Objects)
        {
            if (obj.ObjectKind != ObjectKind.BattleNpc || obj.IsDead) continue;

            var name = obj.Name.TextValue;
            if (name.Length == 0) continue;

            var distance = Vector3.Distance(player.Position, obj.Position);

            if (seen.TryGetValue(name, out var group))
            {
                seen[name] = distance < group.Distance
                    ? (distance, group.Count + 1, obj, group.Wanting)
                    : (group.Distance, group.Count + 1, group.Nearest, group.Wanting);
                continue;
            }

            var wanting = log.Wanting(name);
            if (wanting.Count == 0) continue;

            seen[name] = (distance, 1, obj, wanting);
        }

        foreach (var (name, group) in seen)
            sightings.Add(new Sighting(name, Abbreviations(group.Wanting), group.Distance, group.Count, group.Nearest));

        sightings.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        return sightings;
    }

    private static string Abbreviations(List<Target> wanting)
    {
        var sheet = Plugin.DataManager.GetExcelSheet<ClassJob>();
        var parts = new List<string>();

        foreach (var target in wanting)
        {
            var job = sheet.GetRowOrDefault(target.ClassJob);
            if (job is not null) parts.Add(job.Value.Abbreviation.ExtractText());
        }

        return string.Join(' ', parts);
    }
}
