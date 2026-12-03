using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace TerminusScript;

/// <summary>Each player gets an id that is stable for the day and easy to key tables on. Events carry the name and
/// world next to it; ids seen this session are remembered in memory so log lines can show them as player links.</summary>
public sealed partial class PlayerIds(string secret)
{
    private readonly byte[] key = Encoding.UTF8.GetBytes(secret);
    private readonly ConcurrentDictionary<string, (string Name, uint World)> known = new();

    public string Of(string name, uint homeWorld)
    {
        var id = "p" + Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{name}@{homeWorld}/{DateTime.Now:yyyy-MM-dd}")).AsSpan(0, 6));
        known[id] = (name, homeWorld);
        return id;
    }

    public static string WorldName(uint world) =>
        Plugin.Sheet<Lumina.Excel.Sheets.World>().TryGetRow(world, out var row) ? row.Name.ExtractText() : $"#{world}";

    /// <summary>The text with every known id replaced by a link to that player.</summary>
    public SeString Linked(string text)
    {
        var builder = new SeStringBuilder();
        var at = 0;
        foreach (Match match in Id().Matches(text))
        {
            if (!known.TryGetValue(match.Value, out var player)) continue;
            builder.AddText(text[at..match.Index]).Add(new PlayerPayload(player.Name, player.World)).Add(RawPayload.LinkTerminator);
            at = match.Index + match.Length;
        }

        return builder.AddText(text[at..]).Build();
    }

    [GeneratedRegex(@"\bp[0-9a-f]{12}\b")]
    private static partial Regex Id();
}
