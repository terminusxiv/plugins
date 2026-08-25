using System.Text.Json;

namespace TerminusLogger;

/// <summary>
/// Append-only writer, one file per character per UTC day.
///
/// This is the whole point of the plugin. The client's own chat log is a ring of
/// fixed-size blocks whose index is positional -- file N always holds entries
/// N*1000..(N+1)*1000 and the numbering restarts at 0 on every login -- so each
/// session silently overwrites the previous one from the beginning. Here nothing
/// is ever rewritten: a line, once flushed, is permanent.
/// </summary>
public sealed class JsonlWriter : IDisposable
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string root;
    private readonly object gate = new();
    private StreamWriter? writer;
    private string? openPath;

    public JsonlWriter(string root)
    {
        this.root = root;
        Directory.CreateDirectory(root);
    }

    public string Root => root;

    private string PathFor(string cid, DateTimeOffset when)
    {
        var dir = Path.Combine(root, string.IsNullOrEmpty(cid) ? "unknown" : cid);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{when:yyyy-MM-dd}.jsonl");
    }

    public void Write(Record record)
    {
        var when = DateTimeOffset.FromUnixTimeSeconds(record.Timestamp).ToUniversalTime();
        var path = PathFor(record.ContentId, when);

        lock (gate)
        {
            if (openPath != path)
            {
                writer?.Flush();
                writer?.Dispose();
                writer = new StreamWriter(new FileStream(
                    path, FileMode.Append, FileAccess.Write, FileShare.Read));
                openPath = path;
            }

            writer!.WriteLine(JsonSerializer.Serialize(record, Options));
            // Flushed on every line: a crash or a kill -9 must not cost data,
            // and the volume here is orders of magnitude below the chat log's.
            writer.Flush();
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            writer?.Flush();
            writer?.Dispose();
            writer = null;
            openPath = null;
        }
    }
}
