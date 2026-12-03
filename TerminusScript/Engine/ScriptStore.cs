using System.Text.Json;
using System.Text.Json.Nodes;

namespace TerminusScript;

public sealed class ScriptStore
{
    private readonly string path;
    private readonly long maxBytes;
    private readonly Dictionary<string, string> values;
    private readonly Lock gate = new();
    private long bytes;
    private bool dirty;

    public ScriptStore(string path, long maxBytes)
    {
        this.path = path;
        this.maxBytes = maxBytes;
        values = File.Exists(path)
            ? JsonSerializer.Deserialize<Dictionary<string, JsonNode?>>(File.ReadAllText(path))!
                .ToDictionary(pair => pair.Key, pair => pair.Value?.ToJsonString() ?? "null")
            : [];
        bytes = values.Sum(pair => Size(pair.Key, pair.Value));
    }

    public string? Get(string key)
    {
        lock (gate) return values.GetValueOrDefault(key);
    }

    public void Set(string key, string json)
    {
        lock (gate)
        {
            var after = bytes - (values.TryGetValue(key, out var old) ? Size(key, old) : 0) + Size(key, json);
            if (after > maxBytes) throw new InvalidOperationException($"store is limited to {maxBytes} bytes");
            values[key] = json;
            bytes = after;
            dirty = true;
        }
    }

    public void Delete(string key)
    {
        lock (gate)
        {
            if (!values.Remove(key, out var old)) return;
            bytes -= Size(key, old);
            dirty = true;
        }
    }

    public List<string> Keys(string prefix)
    {
        lock (gate) return values.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
    }

    public Dictionary<string, string> Snapshot(string prefix)
    {
        lock (gate) return values.Where(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary();
    }

    public void Flush()
    {
        string json;
        lock (gate)
        {
            if (!dirty) return;
            json = "{" + string.Join(",", values.Select(pair => $"{JsonSerializer.Serialize(pair.Key)}:{pair.Value}")) + "}";
            dirty = false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, path, overwrite: true);
    }

    public static long Size(string key, string json) => 2L * (key.Length + json.Length);
}
