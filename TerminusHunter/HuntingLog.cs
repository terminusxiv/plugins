using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;

namespace TerminusHunter;

/// <summary>One kill a given class still owes: which entry, and which of the
/// entry's up-to-four target slots it sits in.</summary>
public readonly record struct Target(uint ClassJob, int Entry, int Rank, int TargetSlot, byte Required);

/// <summary>
/// The hunting log for every class at once.
///
/// The game marks a mob only for the class you are on, but the client holds all
/// twelve logs side by side, so the restriction is presentational rather than
/// informational. Two facts make this cheap, both established by reading the
/// live client rather than assumed:
///
/// MonsterNote row ids are <c>ClassJob * 10000 + entry</c>, entries 1..50, ten
/// per rank -- verified across all 600 rows. No name parsing, so no language
/// dependency.
///
/// MonsterNoteManager holds one MonsterNoteRankInfo per log, each carrying ten
/// RankData entries of four count bytes: one running kill count per target slot.
/// Only the rank in progress is stored, and that is the only rank that can be
/// advanced: the ones below it are finished by construction, and the ones above
/// are not open yet, so a kill on them credits nothing.
/// </summary>
public sealed class HuntingLog
{
    internal const uint RowsPerClass = 10000;

    /// Keyed by the target's singular name, which is what a nameplate shows.
    private readonly Dictionary<string, List<Target>> byName = new(StringComparer.OrdinalIgnoreCase);

    /// Manager slot order, derived rather than hardcoded: the twelve logs sorted
    /// by the class row they belong to, Grand Companies last on 100/200/300.
    private readonly uint[] slots;

    public HuntingLog()
    {
        var classes = new SortedSet<uint>();

        foreach (var note in Plugin.DataManager.GetExcelSheet<MonsterNote>())
        {
            var job = note.RowId / RowsPerClass;
            var entry = (int)(note.RowId % RowsPerClass);
            if (entry is < 1 or > 50) continue;
            classes.Add(job);

            for (var i = 0; i < note.MonsterNoteTarget.Count; i++)
            {
                var required = note.Count[i];
                if (required == 0) continue;

                var targetRef = note.MonsterNoteTarget[i];
                if (!targetRef.IsValid) continue;
                var bnpc = targetRef.Value.BNpcName;
                if (!bnpc.IsValid) continue;

                var name = bnpc.Value.Singular.ExtractText();
                if (name.Length == 0) continue;

                if (!byName.TryGetValue(name, out var list))
                    byName[name] = list = [];
                list.Add(new Target(job, entry, (entry - 1) / 10 + 1, i, required));
            }
        }

        slots = [.. classes];
    }

    public int TargetCount => byName.Count;

    /// <summary>Whether this log is one the player can advance at all: a class
    /// they have taken up, or the company they belong to. The other two company
    /// logs exist in the sheet and are never theirs to fill.</summary>
    private static bool Unlocked(uint job)
    {
        if (job >= 100) return Companies.IsOurs(job);

        var classJob = Plugin.DataManager.GetExcelSheet<ClassJob>().GetRowOrDefault(job);
        return classJob is not null && Plugin.PlayerState.GetClassJobLevel(classJob.Value) > 0;
    }

    /// <summary>The class whose log this job fills. Logs belong to classes, not
    /// jobs: a Warrior fills the Marauder log, a Summoner and a Scholar both
    /// fill the Arcanist one. ClassJobParent carries that, so it needs no
    /// pairing by hand.</summary>
    public static uint ClassOf(uint classJob)
    {
        var job = Plugin.DataManager.GetExcelSheet<ClassJob>().GetRowOrDefault(classJob);
        if (job is null) return classJob;

        var parent = job.Value.ClassJobParent.RowId;
        return parent == 0 ? classJob : parent;
    }

    /// <summary>The kills this mob still owes, one per class, unlocked classes
    /// only. Empty for anything that is not a target, which is almost
    /// everything, so this stays a single dictionary miss on the hot path.</summary>
    public List<Target> Wanting(string mobName)
    {
        var wanting = new List<Target>();
        if (!byName.TryGetValue(mobName, out var targets)) return wanting;

        foreach (var target in targets)
            if (!wanting.Exists(t => t.ClassJob == target.ClassJob) && Owes(target))
                wanting.Add(target);

        return wanting;
    }

    /// <summary>Changes whenever any log advances, so nameplates already on
    /// screen can be rebuilt on the kill rather than when the mob next moves in
    /// or out of view.</summary>
    public unsafe ulong Progress()
    {
        var manager = MonsterNoteManager.Instance();
        if (manager is null) return 0;

        var hash = 14695981039346656037UL;
        for (var slot = 0; slot < manager->RankData.Length; slot++)
        {
            ref var info = ref manager->RankData[slot];
            hash = (hash ^ (byte)info.Rank) * 1099511628211UL;
            for (var entry = 0; entry < 10; entry++)
                for (var t = 0; t < 4; t++)
                    hash = (hash ^ info.RankData[entry].Counts[t]) * 1099511628211UL;
        }

        return hash;
    }

    private unsafe bool Owes(Target target)
    {
        var slot = Array.IndexOf(slots, target.ClassJob);
        if (slot < 0) return false;

        if (!Unlocked(target.ClassJob)) return false;

        var manager = MonsterNoteManager.Instance();
        if (manager is null || slot >= manager->RankData.Length) return false;

        ref var info = ref manager->RankData[slot];

        // Rank counts from zero, so the rank being worked on is one higher.
        // Only that rank can be advanced: entries below it are finished, and a
        // kill on a rank that is not open yet credits nothing, so neither is
        // owed in any useful sense.
        var inProgress = info.Rank + 1;
        if (target.Rank != inProgress) return false;

        return info.RankData[(target.Entry - 1) % 10].Counts[target.TargetSlot] < target.Required;
    }

    /// <summary>Where each log stands: the rank in progress, and how many of its
    /// ten entries have a kill on them. A wrong slot mapping shows up here rather
    /// than as a silently mislabelled nameplate.</summary>
    public unsafe List<(uint ClassJob, int Rank, int Touched)> Standing()
    {
        var standing = new List<(uint, int, int)>();

        var manager = MonsterNoteManager.Instance();
        if (manager is null) return standing;

        for (var slot = 0; slot < manager->RankData.Length && slot < slots.Length; slot++)
        {
            ref var info = ref manager->RankData[slot];
            var touched = 0;
            for (var entry = 0; entry < 10; entry++)
                for (var t = 0; t < 4; t++)
                    if (info.RankData[entry].Counts[t] > 0) { touched++; break; }

            standing.Add((slots[slot], info.Rank, touched));
        }

        return standing;
    }
}
