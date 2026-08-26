using Dalamud.Game.Gui.NamePlate;
using Dalamud.Game.Text.SeStringHandling;

namespace TerminusHunter;

/// <summary>
/// Marks a mob's nameplate with the classes that still need it.
///
/// The glyphs are the game's own class icons and the marker is the one the game
/// draws over a target of the class you are on, read off such a plate rather than
/// guessed at, so nothing here invents a look.
///
/// The two are written from different events because they live differently.
/// MarkerIconId is "read from and reset by the game every frame", so it only
/// survives if it is rewritten every frame, which is what OnDataUpdate is for.
/// Text is part of the plate's data and persists, so it is written on
/// OnNamePlateUpdate, which fires only for plates that actually changed.
/// </summary>
public sealed class NamePlates : IDisposable
{
    /// BitmapFontIcon.Gladiator is 128 and ClassJob 1, and the two run together
    /// through Astrologian at 160 and 33.
    private const uint JobGlyph = 127;

    private readonly HuntingLog log;
    private readonly Configuration config;
    private ulong progress;

    public NamePlates(HuntingLog log, Configuration config)
    {
        this.log = log;
        this.config = config;
        progress = log.Progress();
        Plugin.NamePlateGui.OnDataUpdate += OnData;
        Plugin.NamePlateGui.OnNamePlateUpdate += OnUpdate;
    }

    public void Dispose()
    {
        Plugin.NamePlateGui.OnNamePlateUpdate -= OnUpdate;
        Plugin.NamePlateGui.OnDataUpdate -= OnData;
    }

    /// <summary>Every plate, every frame: the marker, and a check for whether a
    /// kill has landed. Without the second, a plate already on screen would keep
    /// claiming the mob is owed until it next moved in or out of view.</summary>
    private void OnData(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        if (!config.Enabled) return;

        var onNow = Plugin.PlayerState.ClassJob.RowId;

        foreach (var handler in handlers)
        {
            var wanting = Wanting(handler);
            if (wanting.Count == 0) continue;

            // The game already marks targets of the class you are on, so that
            // plate is left alone and read instead: it is where the icon id
            // comes from, which beats guessing one and matching it by eye.
            if (wanting.Exists(t => t.ClassJob == onNow))
            {
                if (handler.MarkerIconId <= 0 || handler.MarkerIconId == config.HuntMarker) continue;

                config.HuntMarker = handler.MarkerIconId;
                config.Save();
                continue;
            }

            if (config.HuntMarker > 0) handler.MarkerIconId = config.HuntMarker;
        }

        var now = log.Progress();
        if (now == progress) return;

        progress = now;
        Plugin.NamePlateGui.RequestRedraw();
    }

    private void OnUpdate(INamePlateUpdateContext context, IReadOnlyList<INamePlateUpdateHandler> handlers)
    {
        if (!config.Enabled) return;

        foreach (var handler in handlers)
        {
            var wanting = Wanting(handler);
            if (wanting.Count == 0) continue;

            // Only the closing half is set. An unset part means no change, so
            // the name itself is never written and another plugin's rename
            // survives underneath the glyphs.
            handler.NameParts.TextWrap = (SeString.Empty, Glyphs(wanting));
        }
    }

    private static SeString Glyphs(List<Target> wanting)
    {
        var glyphs = new SeStringBuilder().AddText(" ");
        foreach (var target in wanting)
            glyphs.AddIcon((BitmapFontIcon)(JobGlyph + target.ClassJob));

        return glyphs.Build();
    }

    private List<Target> Wanting(INamePlateUpdateHandler handler)
    {
        if (handler.NamePlateKind != NamePlateKind.BattleNpcEnemy) return [];

        var name = handler.GameObject?.Name.TextValue;
        return string.IsNullOrEmpty(name) ? [] : log.Wanting(name);
    }
}
