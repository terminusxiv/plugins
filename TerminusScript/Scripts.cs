using System.Text.Json.Nodes;

namespace TerminusScript;

/// <summary>The scripts in the scripts folder: what each declares, what the player granted, and the running ones.
/// Scripts run only while a character is logged in, since their data is kept per character.</summary>
public sealed class Scripts : IDisposable
{
    private const int FailuresToDisable = 3;
    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(10);
    private const int LogLines = 200;

    private readonly Configuration config;
    private readonly World world;
    private readonly ActionBudget globalBudget = new(30);
    private readonly Dictionary<string, Entry> entries = [];
    private readonly Lock gate = new();

    public Scripts(Configuration config, World world)
    {
        this.config = config;
        this.world = world;
        Directory.CreateDirectory(Folder);
        Load();
    }

    public static string Folder => Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "scripts");

    public IReadOnlyList<Entry> All
    {
        get
        {
            lock (gate) return entries.Values.OrderBy(entry => entry.File, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>Stops every script, reads the folder again and starts the enabled ones.</summary>
    public void Reload()
    {
        StopAll();
        Load();
        StartEnabled();
    }

    /// <summary>Reads the scripts folder without starting anything: the plugin starts them on its first frame, once
    /// the world has been sampled, so <c>players()</c> and <c>enemies()</c> already answer when a script begins.</summary>
    private void Load()
    {
        lock (gate)
        {
            entries.Clear();
            foreach (var path in Directory.EnumerateFiles(Folder, "*.js"))
            {
                var entry = new Entry(Path.GetFileNameWithoutExtension(path), path);
                try
                {
                    entry.Source = File.ReadAllText(path);
                    entry.Meta = Meta.Read(entry.Source);
                }
                catch (Exception e)
                {
                    entry.Problem = e.Message;
                }

                entries[entry.File] = entry;
            }
        }
    }

    public static string OnDisk(Entry entry) => File.Exists(entry.Path) ? File.ReadAllText(entry.Path) : "";

    /// <summary>Writes the player's edit to the script's file and restarts it with the new source, unless the file
    /// changed on disk since the editor opened it as <paramref name="opened"/>.</summary>
    public bool Save(Entry entry, string source, string opened)
    {
        if (OnDisk(entry) != opened) return false;
        File.WriteAllText(entry.Path, source);
        Stop(entry);
        entry.Source = source;
        entry.Problem = null;
        entry.Meta = null;
        try
        {
            entry.Meta = Meta.Read(source);
        }
        catch (Exception e)
        {
            entry.Problem = e.Message;
        }

        Restart(entry);
        return true;
    }

    /// <summary>A new script from a template, off until the player enables it.</summary>
    public Entry? Create(string file)
    {
        var path = System.IO.Path.Combine(Folder, file + ".js");
        if (file.Length == 0 || file.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 || File.Exists(path)) return null;
        var source = $$"""
            meta({
              name: "{{file}}",
              description: "",
              permissions: {},
            });

            on("emote", ({ name, emote, atMe }) => {
              if (atMe) log(`${name} used ${emote} at me`);
            });

            """;
        File.WriteAllText(path, source);
        var entry = new Entry(file, path) { Source = source, Meta = Meta.Read(source) };
        lock (gate) entries[file] = entry;
        return entry;
    }

    public ScriptSettings Settings(Entry entry)
    {
        if (!config.Scripts.TryGetValue(entry.File, out var settings)) config.Scripts[entry.File] = settings = new ScriptSettings();
        return settings;
    }

    public void SetEnabled(Entry entry, bool enabled)
    {
        var settings = Settings(entry);
        settings.Enabled = enabled;
        if (enabled) settings.DisabledForFailures = false;
        config.Save();
        Restart(entry);
    }

    public void SetGranted(Entry entry, Permission permission, bool granted)
    {
        var settings = Settings(entry);
        if (granted) settings.Granted.Add(permission);
        else settings.Granted.Remove(permission);
        config.Save();
        Restart(entry);
    }

    public void SetLive(Entry entry, bool live)
    {
        Settings(entry).Live = live;
        config.Save();
        Restart(entry);
    }

    /// <summary>Sets one of the script's settings, or with null goes back to its default, and restarts the script.</summary>
    public void SetValue(Entry entry, string key, System.Text.Json.Nodes.JsonNode? value)
    {
        var settings = Settings(entry);
        if (value is null) settings.Values.Remove(key);
        else settings.Values[key] = value.ToJsonString();
        config.Save();
        Restart(entry);
    }

    public void ResetValues(Entry entry)
    {
        Settings(entry).Values.Clear();
        config.Save();
        Restart(entry);
    }

    public void SetStopped(bool stopped)
    {
        config.Stopped = stopped;
        config.Save();
        if (stopped) StopAll();
        else StartEnabled();
    }

    public void StartEnabled()
    {
        if (config.Stopped || Plugin.PlayerState.ContentId == 0) return;
        foreach (var entry in All) Restart(entry);
    }

    public void StopAll()
    {
        foreach (var entry in All) Stop(entry);
    }

    public void Raise(string kind, JsonObject payload)
    {
        foreach (var entry in All)
            entry.Runtime?.Raise(kind, (JsonObject)payload.DeepClone());
    }

    /// <summary>Lets every running script compare the new sample of players and enemies with what it saw before.
    /// Called on the framework thread after each sample.</summary>
    public void Observe()
    {
        foreach (var entry in All)
            if (entry is { Runtime: { } runtime, Sight: { } sight })
                sight.Observe(world.Players, world.Enemies, world.Dead, runtime.Raise);
    }

    public void Dispose() => StopAll();

    private void Restart(Entry entry)
    {
        Stop(entry);
        var settings = Settings(entry);
        if (config.Stopped || !settings.Enabled || settings.DisabledForFailures || entry.Meta is null || Plugin.PlayerState.ContentId == 0)
            return;

        var meta = entry.Meta;
        var caller = new Caller(meta.Name, meta.Permissions.Keys.ToHashSet(), settings.Granted.ToHashSet());
        var store = new ScriptStore(
            Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "data", Plugin.PlayerState.ContentId.ToString(), entry.File + ".json"),
            1_000_000);
        entry.Failures.Clear();
        var values = Setting.Resolve(meta.Settings, settings.Values);
        entry.Runtime = new ScriptRuntime(
            entry.Source!, meta, caller, Actions.Functions(world, settings.Live, Jobs.Picked(meta.Settings, values)), Actions.Reads(world, meta.Radius),
            () => world.StateJson,
            store, new ScriptLimits(), globalBudget,
            line => Log(entry, line, toChat: true),
            failure => Failed(entry, failure),
            values.ToJsonString());
        entry.Sight = new Sight(meta.Radius);
        entry.Runtime.Start();
    }

    private void Stop(Entry entry)
    {
        var runtime = entry.Runtime;
        entry.Runtime = null;
        entry.Sight = null;
        runtime?.Dispose();
    }

    private void Failed(Entry entry, ScriptFailure failure)
    {
        Log(entry, $"failed: {failure.Reason}{(failure.Restarts ? "; restarting" : "")}", toChat: true);
        if (!failure.Counts) return;

        var now = DateTime.UtcNow;
        lock (entry.Failures)
        {
            entry.Failures.Enqueue(now);
            while (entry.Failures.Count > 0 && now - entry.Failures.Peek() > FailureWindow) entry.Failures.Dequeue();
            if (entry.Failures.Count < FailuresToDisable) return;
        }

        Plugin.Framework.RunOnFrameworkThread(() =>
        {
            Settings(entry).DisabledForFailures = true;
            config.Save();
            Stop(entry);
            Log(entry, $"disabled after {FailuresToDisable} failures in {FailureWindow.TotalMinutes:0} minutes; re-enable it in /tscript", toChat: true);
        });
    }

    private static void Log(Entry entry, string line, bool toChat)
    {
        lock (entry.Logs)
        {
            entry.Logs.Add($"{DateTime.Now:HH:mm:ss} {line}");
            if (entry.Logs.Count > LogLines) entry.Logs.RemoveAt(0);
        }

        Plugin.Log.Information($"[{entry.Meta?.Name ?? entry.File}] {line}");

        if (toChat) Plugin.Framework.RunOnFrameworkThread(() => Plugin.Echo(line, entry.Meta?.Name ?? entry.File));
    }

    public sealed class Entry(string file, string path)
    {
        public string File { get; } = file;
        public string Path { get; } = path;
        public string? Source { get; set; }
        public Meta? Meta { get; set; }
        public string? Problem { get; set; }
        public ScriptRuntime? Runtime { get; set; }
        public Sight? Sight { get; set; }
        public List<string> Logs { get; } = [];
        public Queue<DateTime> Failures { get; } = new();
    }
}
