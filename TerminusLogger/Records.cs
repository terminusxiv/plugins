using System.Text.Json.Serialization;

namespace TerminusLogger;

/// <summary>
/// One line of the append-only log. Every record carries the schema version and
/// the owning content ID so a file can be understood in isolation, and so
/// records from different characters can be concatenated without ambiguity.
/// </summary>
public sealed record Record
{
    public const int CurrentSchema = 1;

    [JsonPropertyName("v")]      public int Schema { get; init; } = CurrentSchema;
    [JsonPropertyName("kind")]   public string Kind { get; init; } = "";
    [JsonPropertyName("ts")]     public long Timestamp { get; init; }
    [JsonPropertyName("cid")]    public string ContentId { get; init; } = "";
    [JsonPropertyName("name")]   public string? Name { get; init; }
    [JsonPropertyName("world")]  public string? World { get; init; }

    [JsonPropertyName("snapshot"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Snapshot? Snapshot { get; init; }

    [JsonPropertyName("chat"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChatLine? Chat { get; init; }

    [JsonPropertyName("zone"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ZoneChange? Zone { get; init; }
}

/// <summary>
/// A full reading of everything the client knows about progression at one
/// instant. Snapshots are the reason this plugin exists: the chat log only ever
/// reported <em>deltas</em>, so absolute state (which hunting-log entries remain,
/// how much EXP is banked right now) had to be reconstructed and could not be
/// recovered once a log block was overwritten.
/// </summary>
public sealed class Snapshot
{
    [JsonPropertyName("reason")]          public string Reason { get; init; } = "";
    [JsonPropertyName("territory")]       public uint Territory { get; init; }
    [JsonPropertyName("current_job")]     public uint CurrentJob { get; init; }
    [JsonPropertyName("current_level")]   public int CurrentLevel { get; init; }
    [JsonPropertyName("level_synced")]    public bool IsLevelSynced { get; init; }
    [JsonPropertyName("effective_level")] public int EffectiveLevel { get; init; }
    [JsonPropertyName("grand_company")]   public uint GrandCompany { get; init; }

    /// Keyed by ClassJob abbreviation. A class and its job are distinct rows
    /// sharing one progression track, so MRD and WAR report the same figures.
    [JsonPropertyName("levels")] public Dictionary<string, int> Levels { get; init; } = new();

    /// EXP banked toward the next level, same keying.
    [JsonPropertyName("exp")] public Dictionary<string, int> Exp { get; init; } = new();
}

public sealed class ChatLine
{
    [JsonPropertyName("type")]   public ushort Type { get; init; }
    [JsonPropertyName("sender")] public string Sender { get; init; } = "";
    [JsonPropertyName("text")]   public string Text { get; init; } = "";
}

public sealed class ZoneChange
{
    [JsonPropertyName("territory")] public uint Territory { get; init; }
}
