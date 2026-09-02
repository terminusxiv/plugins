using Lumina.Excel.Sheets;

namespace TerminusHunter;

/// <summary>
/// The Grand Company logs.
///
/// A company's log is linked from the GrandCompany sheet, so which MonsterNote
/// rows belong to which company is read rather than derived from the row
/// numbering. You belong to one company at a time and only that log can be
/// advanced, so the other two never appear.
///
/// These pay company seals rather than experience, which is why they are worth
/// having and also why they are not the point: the mobs overlap with the class
/// logs, so a pass through a zone fills both.
/// </summary>
public static class Companies
{
    /// <summary>The MonsterNote job prefix for a company's log, or 0 if it has
    /// none. Companies use 100, 200 and 300 where a class uses its own row.</summary>
    public static uint LogOf(uint grandCompany)
    {
        var company = Plugin.DataManager.GetExcelSheet<GrandCompany>().GetRowOrDefault(grandCompany);
        if (company is null || !company.Value.MonsterNote.IsValid) return 0;

        return company.Value.MonsterNote.RowId / HuntingLog.RowsPerClass;
    }

    /// <summary>The company whose log this is, or 0 if the job is a class.</summary>
    public static uint For(uint job)
    {
        if (job < 100) return 0;

        foreach (var company in Plugin.DataManager.GetExcelSheet<GrandCompany>())
            if (company.RowId != 0 && LogOf(company.RowId) == job)
                return company.RowId;

        return 0;
    }

    public static bool IsOurs(uint job) =>
        Plugin.PlayerState.GrandCompany.RowId != 0 &&
        LogOf(Plugin.PlayerState.GrandCompany.RowId) == job;

    public static string Name(uint job)
    {
        var company = Plugin.DataManager.GetExcelSheet<GrandCompany>().GetRowOrDefault(For(job));
        return company is null ? "Grand Company" : company.Value.Name.ExtractText();
    }
}
