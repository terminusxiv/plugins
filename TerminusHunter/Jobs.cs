using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Lumina.Excel.Sheets;

namespace TerminusHunter;

/// <summary>
/// Switching to the class a target is owed to, through the player's own gearsets.
///
/// A job counts for its class: the Archer hunting log is the one a Bard fills, so
/// a Bard gearset satisfies an Archer entry. That relation is read from
/// ClassJobParent rather than listed, so it needs no upkeep.
/// </summary>
public static class Jobs
{
    /// <summary>The player's gearset for this class, or -1 if they have none.</summary>
    public static unsafe int GearsetFor(uint classJob)
    {
        var module = RaptureGearsetModule.Instance();
        if (module is null) return -1;

        for (var id = 0; id < 100; id++)
        {
            var gearset = module->GetGearset(id);
            if (gearset is null || !gearset->Flags.HasFlag(RaptureGearsetModule.GearsetFlag.Exists)) continue;
            if (Covers(gearset->ClassJob, classJob)) return id;
        }

        return -1;
    }

    public static unsafe void Equip(int gearset)
    {
        var module = RaptureGearsetModule.Instance();
        if (module is not null) module->EquipGearset(gearset, 0);
    }

    private static bool Covers(uint gearsetClassJob, uint classJob)
    {
        if (gearsetClassJob == classJob) return true;

        var job = Plugin.DataManager.GetExcelSheet<ClassJob>().GetRowOrDefault(gearsetClassJob);
        return job is not null && job.Value.ClassJobParent.RowId == classJob;
    }
}
