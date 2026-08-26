using System.Numerics;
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

    /// Multiplier on the marker we add, so the gold one the game draws itself
    /// stays the one that stands out. Neutral grey fades it without shifting the
    /// hue; a coloured pick tints it. It can only darken, so the game's own
    /// marker is never altered.
    public Vector3 MarkerTint { get; set; } = new(0.6f, 0.6f, 0.6f);

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
