using System.Numerics;
using Dalamud.Game.Gui.NamePlate;
using Dalamud.Game.Text.SeStringHandling;
using FFXIVClientStructs.FFXIV.Client.UI;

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

        // The log belongs to the class, so a Warrior counts as a Marauder here.
        var onNow = HuntingLog.ClassOf(Plugin.PlayerState.ClassJob.RowId);

        foreach (var handler in handlers)
        {
            var wanting = Wanting(handler);
            var borrowed = false;

            // The game already marks targets of the class you are on, so that
            // plate is left alone and read instead: it is where the icon id
            // comes from, which beats guessing one and matching it by eye.
            if (wanting.Count > 0 && wanting.Exists(t => t.ClassJob == onNow))
            {
                if (handler.MarkerIconId > 0 && handler.MarkerIconId != config.HuntMarker)
                {
                    config.HuntMarker = handler.MarkerIconId;
                    config.Save();
                }
            }
            else if (wanting.Count > 0 && config.HuntMarker > 0)
            {
                handler.MarkerIconId = config.HuntMarker;
                borrowed = true;
            }

            // Plates are recycled between mobs, so the tint is cleared on the
            // ones that are not ours rather than left to follow the index onto
            // someone else's marker.
            Tint(handler, borrowed ? config.MarkerTint : Vector3.One);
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

    /// <summary>The game's marker means the class you are on needs this. Ours
    /// means a different one does, so it is faded to keep the urgent one ahead.
    /// Multiply cannot brighten, so the game's own marker is never altered.</summary>
    private static unsafe void Tint(INamePlateUpdateHandler handler, Vector3 tint)
    {
        var plate = (AddonNamePlate.NamePlateObject*)handler.NamePlateObjectAddress;
        if (plate is null || plate->MarkerIcon is null) return;

        ref var node = ref plate->MarkerIcon->AtkResNode;
        node.MultiplyRed = (byte)(tint.X * 100);
        node.MultiplyGreen = (byte)(tint.Y * 100);
        node.MultiplyBlue = (byte)(tint.Z * 100);
    }

    /// <summary>Classes have a glyph in the text font and the Grand Companies do
    /// not -- their crest is a texture, which text cannot carry -- so the company
    /// is named instead. There is only ever one of them, so a word is enough.</summary>
    private static SeString Glyphs(List<Target> wanting)
    {
        var glyphs = new SeStringBuilder().AddText(" ");
        var company = false;

        foreach (var target in wanting)
        {
            if (target.ClassJob >= 100) { company = true; continue; }

            glyphs.AddIcon((BitmapFontIcon)(JobGlyph + target.ClassJob));
        }

        if (company) glyphs.AddText(" GC");

        return glyphs.Build();
    }

    private List<Target> Wanting(INamePlateUpdateHandler handler)
    {
        if (handler.NamePlateKind != NamePlateKind.BattleNpcEnemy) return [];

        var name = handler.GameObject?.Name.TextValue;
        return string.IsNullOrEmpty(name) ? [] : log.Wanting(name);
    }
}
