using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace TerminusHunter;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static IPlayerState PlayerState { get; private set; } = null!;
    [PluginService] internal static IDataManager DataManager { get; private set; } = null!;
    [PluginService] internal static INamePlateGui NamePlateGui { get; private set; } = null!;
    [PluginService] internal static IObjectTable Objects { get; private set; } = null!;
    [PluginService] internal static ITargetManager Targets { get; private set; } = null!;
    [PluginService] internal static ICommandManager Commands { get; private set; } = null!;
    [PluginService] internal static IPluginLog Log { get; private set; } = null!;

    public Configuration Config { get; }
    public HuntingLog HuntingLog { get; }

    private readonly WindowSystem windows = new("TerminusHunter");
    private readonly MainWindow main;
    private readonly NamePlates namePlates;

    public Plugin()
    {
        Config = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        HuntingLog = new HuntingLog();
        namePlates = new NamePlates(HuntingLog, Config);

        main = new MainWindow(this);
        windows.AddWindow(main);

        Commands.AddHandler("/thunter", new CommandInfo((_, _) => main.Toggle())
        {
            HelpMessage = "Open Terminus Hunter.",
        });

        PluginInterface.UiBuilder.Draw += windows.Draw;
        PluginInterface.UiBuilder.OpenMainUi += main.Toggle;
        PluginInterface.UiBuilder.OpenConfigUi += main.Toggle;
    }

    public void Dispose()
    {
        PluginInterface.UiBuilder.OpenConfigUi -= main.Toggle;
        PluginInterface.UiBuilder.OpenMainUi -= main.Toggle;
        PluginInterface.UiBuilder.Draw -= windows.Draw;
        Commands.RemoveHandler("/thunter");
        windows.RemoveAllWindows();
        namePlates.Dispose();
    }

    /// <summary>Nameplates are only rebuilt as they change, so a settings change
    /// needs an explicit redraw to take effect on what is already on screen.</summary>
    public void Redraw() => NamePlateGui.RequestRedraw();
}
