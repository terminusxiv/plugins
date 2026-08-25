using Dalamud.Game.Gui.Dtr;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Plugin.Services;

namespace TerminusLogger;

/// <summary>Server-info-bar readout: recording state and today's record count.</summary>
public sealed class DtrEntry : IDisposable
{
    private readonly IDtrBarEntry entry;
    private readonly Configuration config;
    private string last = "";

    public DtrEntry(IDtrBar bar, Configuration config, Action onClick)
    {
        this.config = config;
        entry = bar.Get("Terminus Logger", new SeString());
        entry.OnClick = _ => onClick();
        entry.Tooltip = new SeString().Append("Terminus Logger — click to open");
    }

    public void Update(long records)
    {
        entry.Shown = config.ShowDtr;
        if (!config.ShowDtr) return;

        var text = config.Recording ? $"On ({records} today)" : "Off";
        if (text == last) return;
        last = text;
        entry.Text = new SeString().Append($" {text}");
    }

    public void Dispose() => entry.Remove();
}
