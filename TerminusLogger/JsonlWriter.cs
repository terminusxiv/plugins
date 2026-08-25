using System.Text.Json;

namespace TerminusLogger;

/// <summary>
/// Append-only writer, one file per character per recording session. A session
/// runs from Record to Pause, so no file is held open while recording is off and
/// a finished one can be moved without stopping the plugin.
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
    private string? session;

    public JsonlWriter(string root)
    {
        this.root = root;
        Directory.CreateDirectory(root);
    }

    public string Root => root;

    private string PathFor(string cid)
    {
        var dir = Path.Combine(root, string.IsNullOrEmpty(cid) ? "unknown" : cid);
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{session}.jsonl");
    }

    public void Write(Record record)
    {
        lock (gate)
        {
            // Stamped on the first line rather than when recording started, so a
            // session that never writes leaves no empty file behind.
            session ??= DateTime.UtcNow.ToString("yyyy-MM-dd'T'HHmmss'Z'");
            var path = PathFor(record.ContentId);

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

    /// <summary>Ends the current session. Called on every Record/Pause flip:
    /// closing is what frees the finished file, and the next line opens a new
    /// one.</summary>
    public void Roll()
    {
        lock (gate)
        {
            writer?.Flush();
            writer?.Dispose();
            writer = null;
            openPath = null;
            session = null;
        }
    }

    public void Dispose() => Roll();
}
