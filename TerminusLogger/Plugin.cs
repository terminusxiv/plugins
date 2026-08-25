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
    private readonly Queue<string> recent = new();

    private DateTime lastSnapshot = DateTime.MinValue;
    private long snapshots;
    private long chats;

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        writer = new JsonlWriter(Path.Combine(PluginInterface.GetPluginConfigDirectory(), "log"));

        main = new MainWindow(this);
        settings = new ConfigWindow(this);
        windows.AddWindow(main);
        windows.AddWindow(settings);
        dtr = new DtrEntry(DtrBar, Config, main.Toggle);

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
        dtr.Dispose();
        writer.Dispose();
    }

    public IReadOnlyCollection<string> Recent => recent;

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
                snapshots, chats,
                lastSnapshot == DateTime.MinValue ? null : lastSnapshot.ToLocalTime().ToString("HH:mm:ss"),
                fraction);
        }
    }

    public void SnapshotNow(string reason) => Snapshot(reason);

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

    private void Emit(Record record, string note)
    {
        try
        {
            writer.Write(record);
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
        Emit(Envelope("snapshot") with { Snapshot = snap }, $"snapshot ({reason})");
        snapshots++;
        lastSnapshot = DateTime.UtcNow;
    }

    private void OnLogin() => Snapshot("login");

    private void OnTerritoryChanged(uint territory)
    {
        if (!Config.Recording) return;
        Emit(Envelope("zone") with { Zone = new ZoneChange { Territory = territory } }, $"zone {territory}");
        Snapshot("zone");
    }

    private void OnChat(IHandleableChatMessage message)
    {
        if (!Config.Recording || !Config.CaptureChat) return;
        Emit(Envelope("chat") with
        {
            Chat = new ChatLine
            {
                Type = (ushort)message.LogKind,
                Source = (ushort)message.SourceKind,
                Target = (ushort)message.TargetKind,
                // Original, not the possibly rewritten Message: plugins edit chat
                // in flight, and the log should hold what the game said.
                Raw = Convert.ToBase64String(message.OriginalMessage.Data.Span),
                RawSender = Convert.ToBase64String(message.OriginalSender.Data.Span),
                Modified = message.MessageModified || message.SenderModified,
            },
            // Rendered only for the RECENT feed, which is a window, not a record.
        }, message.Message.TextValue);
        chats++;
    }

    private void OnUpdate(IFramework _)
    {
        dtr.Update(snapshots + chats);
        if (!Config.Recording || !PlayerState.IsLoaded) return;
        if ((DateTime.UtcNow - lastSnapshot).TotalMinutes >= Config.SnapshotMinutes)
            Snapshot("periodic");
    }
}

public readonly record struct Status(
    bool LoggedIn, string Name, string Job, int Level,
    long Snapshots, long Chats, string? LastSnapshot, float SinceSnapshotFraction);
