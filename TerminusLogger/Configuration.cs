using Dalamud.Configuration;

namespace TerminusLogger;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool Recording { get; set; } = true;
    public bool ShowDtr { get; set; } = true;
    public bool CaptureChat { get; set; } = true;
    public int SnapshotMinutes { get; set; } = 5;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
