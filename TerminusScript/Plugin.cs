using Dalamud.Game.Command;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using Lumina.Excel;

namespace TerminusScript;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IClientState ClientState { get; private set; } = null!;
    [PluginService] internal static IObjectTable Objects { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static IFramework Framework { get; private set; } = null!;
    [PluginService] internal static ICondition Condition { get; private set; } = null!;
    [PluginService] internal static IDutyState DutyState { get; private set; } = null!;
    [PluginService] internal static IChatGui Chat { get; private set; } = null!;
    [PluginService] internal static ITargetManager Targets { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IGameInteropProvider Interop { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;
    [PluginService] internal static ITextureProvider Textures { get; private set; } = null!;

    internal static PlayerIds Ids { get; private set; } = null!;

    /// <summary>A line in the player's own chat log, on the Echo channel scripts never receive, with player ids as links.</summary>
    internal static void Echo(string line, string tag) => Chat.Print(new XivChatEntry
    {
        Type = XivChatType.Echo,
        Message = new SeStringBuilder().AddText($"[{tag}] ").Append(Ids.Linked(line)).Build(),
    });

    internal static ExcelSheet<T> Sheet<T>() where T : struct, IExcelRow<T> => DataManager.GetExcelSheet<T>();

    public Configuration Config { get; }

    public Scripts Scripts { get; }

    private readonly World world;
    private readonly Events events;
    private readonly EmoteHook emotes;
    private readonly WindowSystem windows = new("TerminusScript");
    private readonly MainWindow main;
    private bool started;

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Config.PlayerIdSecret.Length == 0)
        {
            Config.PlayerIdSecret = Configuration.NewSecret();
            Config.Save();
        }

        var ids = Ids = new PlayerIds(Config.PlayerIdSecret);
        Scripts? scripts = null;
        world = new World(ids, (kind, payload) => scripts?.Raise(kind, payload), () => scripts?.Observe());
        Scripts = scripts = new Scripts(Config, world);
        events = new Events(ids, Scripts.Raise, () => Scripts.StartEnabled(), () => Scripts.StopAll());
        emotes = new EmoteHook(ids, Scripts.Raise);

        main = new MainWindow(this);
        windows.AddWindow(main);
        Commands.AddHandler("/tscript", new CommandInfo(OnCommand)
        {
            HelpMessage = "Open Terminus Script. /tscript stop stops every script; /tscript resume lets them run again.",
        });

        Framework.Update += OnUpdate;
        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += main.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += main.Toggle;
    }

    public void Dispose()
    {
        Framework.Update -= OnUpdate;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi -= main.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi -= main.Toggle;
        Commands.RemoveHandler("/tscript");
        windows.RemoveAllWindows();
        emotes.Dispose();
        events.Dispose();
        Scripts.Dispose();
    }

    private void OnUpdate(IFramework framework)
    {
        world.Update();
        if (started) return;
        started = true;
        Scripts.StartEnabled();
    }

    private void OnCommand(string command, string arguments)
    {
        switch (arguments.Trim().ToLowerInvariant())
        {
            case "stop":
                Scripts.SetStopped(true);
                Echo("every script stopped; /tscript resume to let them run", "TerminusScript");
                break;
            case "resume":
                Scripts.SetStopped(false);
                Echo("scripts resumed", "TerminusScript");
                break;
            default:
                main.Toggle();
                break;
        }
    }
}
