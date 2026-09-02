using Lumina.Excel.Sheets;

namespace TerminusHunter;

/// <summary>
/// The Grand Company logs.
///
/// Their MonsterNote rows are 100xxxx, 200xxxx and 300xxxx -- "Maelstrom 01",
/// "Order of the Twin Adder 01", "Immortal Flames 01" -- which is the order of
/// the GrandCompany sheet, where row 1 is the Maelstrom. So the row prefix over
/// a hundred is the company.
///
/// You belong to one company at a time and only that log can be advanced, so
/// the other two never appear.
///
/// These pay company seals rather than experience, which is why they are a side
/// benefit: the mobs overlap with the class logs, so one pass fills both.
/// </summary>
public static class Companies
{
    public static uint For(uint job) => job / 100;

    public static bool IsOurs(uint job) =>
        For(job) != 0 && For(job) == Plugin.PlayerState.GrandCompany.RowId;

    public static string Name(uint job)
    {
        var company = Plugin.DataManager.GetExcelSheet<GrandCompany>().GetRowOrDefault(For(job));
        return company is null ? "Grand Company" : company.Value.Name.ExtractText();
    }
}
