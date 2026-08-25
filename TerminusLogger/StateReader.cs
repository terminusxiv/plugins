using Lumina.Excel.Sheets;

namespace TerminusLogger;

/// <summary>
/// Reads absolute progression state through Dalamud's supported services.
///
/// IPlayerState.GetClassJobLevel / GetClassJobExperience replace what used to
/// require unsafe FFXIVClientStructs pointer reads, so nothing here breaks when
/// game struct offsets shift. Everything is state the chat log could only ever
/// imply: EXP is read exactly rather than reconstructed from "You gain N
/// experience points" lines, whose wording changes under a soul crystal and
/// which cannot be told apart from a deep dungeon's internal level track.
/// </summary>
public static class StateReader
{
    public static Snapshot? Read(string reason)
    {
        if (!Plugin.PlayerState.IsLoaded)
            return null;

        var levels = new Dictionary<string, int>();
        var exp = new Dictionary<string, int>();

        foreach (var job in Plugin.DataManager.GetExcelSheet<ClassJob>())
        {
            if (job.RowId == 0) continue;
            var level = Plugin.PlayerState.GetClassJobLevel(job);
            if (level <= 0) continue;
            // Keyed by ClassJob row: a class and its job are separate rows but
            // share progression, so both report the same figures.
            levels[job.Abbreviation.ExtractText()] = level;
            exp[job.Abbreviation.ExtractText()] = Plugin.PlayerState.GetClassJobExperience(job);
        }

        return new Snapshot
        {
            Reason = reason,
            Territory = Plugin.ClientState.TerritoryType,
            CurrentJob = Plugin.PlayerState.ClassJob.RowId,
            CurrentLevel = Plugin.PlayerState.Level,
            IsLevelSynced = Plugin.PlayerState.IsLevelSynced,
            EffectiveLevel = Plugin.PlayerState.EffectiveLevel,
            GrandCompany = Plugin.PlayerState.GrandCompany.RowId,
            Levels = levels,
            Exp = exp,
        };
    }
}
