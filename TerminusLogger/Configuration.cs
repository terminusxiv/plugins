using Dalamud.Configuration;

namespace TerminusLogger;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool Recording { get; set; } = true;

    /// A JSON Path deciding what reaches disk; empty keeps everything. Every hook
    /// stays subscribed whatever this says, so a kind keeps proving it arrives --
    /// and keeps counting -- while costing no disk.
    public string Filter { get; set; } = "";

    public bool ShowDtr { get; set; } = true;
    public int SnapshotMinutes { get; set; } = 5;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
