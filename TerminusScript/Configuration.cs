using System.Security.Cryptography;
using Dalamud.Configuration;

namespace TerminusScript;

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 1;

    public Dictionary<string, ScriptSettings> Scripts { get; set; } = [];

    public bool Stopped { get; set; }

    public string PlayerIdSecret { get; set; } = "";

    public static string NewSecret() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}

[Serializable]
public sealed class ScriptSettings
{
    public bool Enabled { get; set; }

    public HashSet<Permission> Granted { get; set; } = [];

    public bool DisabledForFailures { get; set; }

    public bool Live { get; set; }

    /// <summary>The values the player set for the script's <c>meta.settings</c>, each as JSON text; a key not here, or
    /// a value that no longer fits, reads as the default.</summary>
    public Dictionary<string, string> Values { get; set; } = [];
}
