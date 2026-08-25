using Dalamud.Game.Chat;
using Dalamud.Game.Command;
using Dalamud.Game.Gui.Dtr;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace XIVProgress;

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
    // From the assembly, not PluginInterface.Manifest: a dev plugin's manifest
    // carries no AssemblyVersion unless DalamudPackager wrote it.
    public string Version => typeof(Plugin).Assembly.GetName().Version?.ToString(3) ?? "dev";

    private readonly WindowSystem windows = new("XIVProgress");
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

        Commands.AddHandler("/xivprogress", new CommandInfo((_, _) => main.Toggle())
        {
            HelpMessage = "Open XIVProgress.",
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

        Commands.RemoveHandler("/xivprogress");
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
            Log.Error(ex, "XIVProgress: write failed");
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
        var text = message.Message.TextValue;
        Emit(Envelope("chat") with
        {
            Chat = new ChatLine
            {
                Type = (ushort)message.LogKind,
                Sender = message.Sender.TextValue,
                Text = text,
            },
        }, text);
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
