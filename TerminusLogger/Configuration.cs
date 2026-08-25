using Dalamud.Configuration;

namespace TerminusLogger;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool Recording { get; set; } = true;

    /// Kinds seen but not written. Muting leaves the hook subscribed, so a kind
    /// keeps proving it arrives -- and keeps counting -- while costing no disk.
    public HashSet<string> MutedKinds { get; set; } = new();

    public bool ShowDtr { get; set; } = true;
    public bool CaptureChat { get; set; } = true;
    public int SnapshotMinutes { get; set; } = 5;

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
