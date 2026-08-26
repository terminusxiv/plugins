using System.Text.Json.Nodes;
using Json.Path;

namespace TerminusLogger;

/// <summary>
/// What gets written, as one JSON Path (RFC 9535) compiled once and run against
/// each record.
///
/// The expression reads as though the log were a single array of records, so the
/// string that decides what is kept here is the same string that queries the
/// finished file afterwards. Union is the language's job, which is why this is
/// one expression rather than a list of them.
/// </summary>
public sealed class Filter
{
    /// <summary>Ready-made expressions, offered as buttons.</summary>
    public static readonly (string Label, string Path)[] Presets =
    [
        ("Everything", ""),
        ("Chat", "$[?@.kind=='chat']"),
        ("No chat", "$[?@.kind!='chat']"),
        ("Progress", "$[?@.kind=='snapshot' || @.kind=='level' || @.kind=='job' || @.kind=='unlock']"),
    ];

    private JsonPath? path;

    public string Source { get; private set; } = "";

    /// <summary>Set while <see cref="Source"/> is neither empty nor parseable.</summary>
    public string? Error { get; private set; }

    public void Set(string source)
    {
        Source = source;
        path = null;
        Error = null;

        if (string.IsNullOrWhiteSpace(source)) return;
        if (JsonPath.TryParse(source, out var parsed)) path = parsed;
        else Error = "not a JSON Path";
    }

    /// <summary>Whether the record survives. Nothing to match against keeps
    /// everything: a half-typed expression must cost noise, never data.</summary>
    public bool Allows(JsonNode record)
    {
        if (path is null) return true;

        // The expression is written against the whole log, so the record is
        // offered as the one-line log it is. Emptied afterwards because a node
        // may hold only one parent, and this one has still to be written.
        var log = new JsonArray(record);
        var kept = path.Evaluate(log).Matches.Count > 0;
        log.Clear();
        return kept;
    }
}
