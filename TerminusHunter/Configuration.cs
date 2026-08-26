using Dalamud.Configuration;

namespace TerminusHunter;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public bool Enabled { get; set; } = true;

    /// The marker the game itself draws over a target of the class you are on,
    /// learned by reading one rather than guessing an id. Saved so it survives a
    /// reload instead of being relearned on every login.
    public int HuntMarker { get; set; }

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
