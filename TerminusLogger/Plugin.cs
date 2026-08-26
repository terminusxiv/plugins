using System.Text.Json;
using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace TerminusLogger;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] internal static IDutyState DutyState { get; private set; } = null!;
    [PluginService] internal static IUnlockState UnlockState { get; private set; } = null!;
    [PluginService] internal static IGameInventory GameInventory { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IToastGui ToastGui { get; private set; } = null!;
    [PluginService] internal static IFlyTextGui FlyTextGui { get; private set; } = null!;
    [PluginService] internal static IMarketBoard MarketBoard { get; private set; } = null!;
    [PluginService] internal static IGameConfig GameConfig { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IDtrBar DtrBar { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    public Configuration Config { get; }

    private readonly WindowSystem windows = new("TerminusLogger");
    private readonly MainWindow main;
    private readonly ConfigWindow settings;
    private readonly JsonlWriter writer;
    private readonly DtrEntry dtr;
    private readonly GameEvents gameEvents;
    private readonly Filter filter = new();
    private readonly Queue<string> recent = new();
    private readonly Dictionary<string, long> seen = new();

    private DateTime lastSnapshot = DateTime.MinValue;
    private long records;
    private long filtered;

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        writer = new JsonlWriter(Path.Combine(PluginInterface.GetPluginConfigDirectory(), "log"));
        filter.Set(Config.Filter);

        main = new MainWindow(this);
        settings = new ConfigWindow(this);
        windows.AddWindow(main);
        windows.AddWindow(settings);
        dtr = new DtrEntry(DtrBar, Config, main.Toggle);
        gameEvents = new GameEvents(this);

        Commands.AddHandler("/tlogger", new CommandInfo((_, _) => main.Toggle())
        {
            HelpMessage = "Open Terminus Logger.",
        });

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += main.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += settings.Toggle;
        ClientState.Login += OnLogin;
        ClientState.TerritoryChanged += OnTerritoryChanged;
        ChatGui.ChatMessage += OnChat;
        Framework.Update += OnUpdate;

        if (PlayerState.IsLoaded) Snapshot("load");
    }

    public void Dispose()
    {
        // Lines are flushed as they are written, so only a closing snapshot is
        // at stake here -- there is no buffered tail to lose.
        if (PlayerState.IsLoaded) Snapshot("unload");

        Framework.Update -= OnUpdate;
        ChatGui.ChatMessage -= OnChat;
        ClientState.TerritoryChanged -= OnTerritoryChanged;
        ClientState.Login -= OnLogin;
        PluginInterface.UiBuilder.OpenConfigUi -= settings.Toggle;
        PluginInterface.UiBuilder.OpenMainUi -= main.Toggle;
        PluginInterface.UiBuilder.Draw -= windows.Draw;

        Commands.RemoveHandler("/tlogger");
        windows.RemoveAllWindows();
        gameEvents.Dispose();
        dtr.Dispose();
        writer.Dispose();
    }

    public IReadOnlyCollection<string> Recent => recent;

    /// Every kind this session has produced, with how many times, written or not.
    public IReadOnlyDictionary<string, long> Seen => seen;

    public Filter Filter => filter;

    public void SetFilter(string source)
    {
        filter.Set(source);
        Config.Filter = source;
        Config.Save();
    }

    public Status Status
    {
        get
        {
            var loaded = PlayerState.IsLoaded;
            var fraction = Config.SnapshotMinutes <= 0 ? 0f : Math.Clamp(
                (float)((DateTime.UtcNow - lastSnapshot).TotalMinutes / Config.SnapshotMinutes), 0f, 1f);
            return new Status(
                loaded,
                loaded ? PlayerState.CharacterName : "",
                loaded ? PlayerState.ClassJob.Value.Abbreviation.ExtractText() : "",
                loaded ? PlayerState.Level : 0,
                records, filtered,
                lastSnapshot == DateTime.MinValue ? null : lastSnapshot.ToLocalTime().ToString("HH:mm:ss"),
                fraction);
        }
    }

    public void SnapshotNow(string reason) => Snapshot(reason);

    /// One line per event kind: the kind names the shape of <paramref name="data"/>,
    /// so a new event costs a call rather than a field on Record.
    internal void Track(string kind, object? data, string? note = null)
    {
        if (!Config.Recording) return;

        // Counted before the filter: a dropped kind still has to prove it fires
        // and what it carries, which is the whole point of keeping it hooked.
        seen[kind] = seen.GetValueOrDefault(kind) + 1;

        var record = Envelope(kind) with { Data = data };

        // Serialized once and spent twice: the filter reads this node, and the
        // same node is what lands on disk.
        var node = JsonSerializer.SerializeToNode(record, Record.Options)!;
        if (!filter.Allows(node))
        {
            filtered++;
            return;
        }

        Emit(record.ContentId, node.ToJsonString(Record.Options), note ?? kind);
        records++;
    }

    /// <summary>The Record/Pause switch, and the only way to flip it: each flip
    /// closes the current file, so one file is one unbroken run of recording.</summary>
    public void SetRecording(bool on)
    {
        Config.Recording = on;
        Config.Save();
        writer.Roll();
    }

    public void ToggleConfigUi() => settings.Toggle();

    public void OpenLogFolder() => System.Diagnostics.Process.Start(
        new System.Diagnostics.ProcessStartInfo { FileName = writer.Root, UseShellExecute = true });

    private Record Envelope(string kind) => new()
    {
        Kind = kind,
        Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        ContentId = PlayerState.IsLoaded ? PlayerState.ContentId.ToString("X16") : "",
        Name = PlayerState.IsLoaded ? PlayerState.CharacterName : null,
        World = PlayerState.IsLoaded ? PlayerState.HomeWorld.Value.Name.ExtractText() : null,
    };

    private void Emit(string contentId, string line, string note)
    {
        try
        {
            writer.Write(contentId, line);
            recent.Enqueue($"{DateTime.Now:HH:mm:ss}  {note}");
            while (recent.Count > 8) recent.Dequeue();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "write failed");
        }
    }

    private void Snapshot(string reason)
    {
        if (!Config.Recording) return;
        var snap = StateReader.Read(reason);
        if (snap is null) return;
        Track("snapshot", snap, $"snapshot ({reason})");
        lastSnapshot = DateTime.UtcNow;
    }

    private void OnLogin() => Snapshot("login");

    private void OnTerritoryChanged(uint territory)
    {
        Track("zone", new { territory }, $"zone {territory}");
        Snapshot("zone");
    }

    private void OnChat(IHandleableChatMessage message)
    {
        Track("chat", new ChatLine
        {
            Type = (ushort)message.LogKind,
            Source = (ushort)message.SourceKind,
            Target = (ushort)message.TargetKind,
            // Original, not the possibly rewritten Message: plugins edit chat
            // in flight, and the log should hold what the game said.
            Raw = Convert.ToBase64String(message.OriginalMessage.Data.Span),
            RawSender = Convert.ToBase64String(message.OriginalSender.Data.Span),
            Modified = message.MessageModified || message.SenderModified,
            // Rendered only for the RECENT feed, which is a window, not a record.
        }, message.Message.TextValue);
    }

    private void OnUpdate(IFramework _)
    {
        dtr.Update(records);
        if (!Config.Recording || !PlayerState.IsLoaded) return;
        if ((DateTime.UtcNow - lastSnapshot).TotalMinutes >= Config.SnapshotMinutes)
            Snapshot("periodic");
    }
}

public readonly record struct Status(
    bool LoggedIn, string Name, string Job, int Level,
    long Records, long Filtered, string? LastSnapshot, float SinceSnapshotFraction);
