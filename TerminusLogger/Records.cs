using System.Text.Json;
using System.Text.Json.Serialization;

namespace TerminusLogger;

/// <summary>
/// One line of the append-only log. Every record carries the schema version and
/// the owning content ID so a file can be understood in isolation, and so
/// records from different characters can be concatenated without ambiguity.
/// </summary>
public sealed record Record
{
    public const int CurrentSchema = 4;

    /// One line, with absent values left out rather than written as null.
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    [JsonPropertyName("v")]      public int Schema { get; init; } = CurrentSchema;
    [JsonPropertyName("kind")]   public string Kind { get; init; } = "";
    [JsonPropertyName("ts")]     public long Timestamp { get; init; }
    [JsonPropertyName("cid")]    public string ContentId { get; init; } = "";
    [JsonPropertyName("name")]   public string? Name { get; init; }
    [JsonPropertyName("world")]  public string? World { get; init; }

    /// Shape is whatever <see cref="Kind"/> names. One slot rather than one
    /// nullable property per kind, so a new event costs a call site and nothing
    /// here.
    [JsonPropertyName("data"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public object? Data { get; init; }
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

/// <summary>
/// A chat line as the game emitted it. Message and sender are base64 of the
/// encoded SeString rather than rendered text: TextValue keeps only what a
/// reader would see and discards the payloads behind item, player and map links
/// -- the item id, the speaker's home world, the map's territory and raw
/// coordinates. Rendering is reversible, discarding is not.
/// </summary>
public sealed class ChatLine
{
    [JsonPropertyName("type")]       public ushort Type { get; init; }

    /// XivChatRelationKind for the acting and targeted entities. The kind says
    /// only that an effect was gained or an action used; without these, whose
    /// effect it was is recoverable solely by parsing the English sentence,
    /// which is the same loss as storing rendered text.
    [JsonPropertyName("src")]        public ushort Source { get; init; }
    [JsonPropertyName("dst")]        public ushort Target { get; init; }

    [JsonPropertyName("raw")]        public string Raw { get; init; } = "";
    [JsonPropertyName("raw_sender")] public string RawSender { get; init; } = "";

    /// Whether another plugin rewrote the line before we saw it. The raw fields
    /// hold the original either way; this says whether the rendered chat differed.
    [JsonPropertyName("modified")]   public bool Modified { get; init; }
}
