using System.Text.Json.Nodes;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Hooking;
using FFXIVClientStructs.FFXIV.Client.Game.Control;
using Lumina.Excel.Sheets;

namespace TerminusScript;

/// <summary>Raises <c>emote</c> each time another player plays one, from the game's own PlayEmote call, so short
/// emotes aren't missed between samples. Same hook as EmoteLog (RokasKil/EmoteLog, Hooks/EmoteReaderHook.cs).</summary>
public sealed unsafe class EmoteHook : IDisposable
{
    private readonly PlayerIds ids;
    private readonly System.Action<string, JsonObject> raise;
    private readonly Hook<EmoteController.Delegates.PlayEmote>? hook;

    public EmoteHook(PlayerIds ids, System.Action<string, JsonObject> raise)
    {
        this.ids = ids;
        this.raise = raise;
        try
        {
            hook = Plugin.Interop.HookFromAddress<EmoteController.Delegates.PlayEmote>(EmoteController.Addresses.PlayEmote.Value, Detour);
            hook.Enable();
        }
        catch (Exception e)
        {
            Plugin.Log.Warning(e, "no emote hook; scripts get no emote events");
        }
    }

    public void Dispose() => hook?.Dispose();

    private bool Detour(EmoteController* controller, uint emoteId, EmoteController.PlayEmoteOption* options)
    {
        var result = hook!.OriginalDisposeSafe(controller, emoteId, options);
        try
        {
            Raise(controller, emoteId, options);
        }
        catch (Exception e)
        {
            Plugin.Log.Error(e, "emote event");
        }

        return result;
    }

    private void Raise(EmoteController* controller, uint emoteId, EmoteController.PlayEmoteOption* options)
    {
        var me = Plugin.Objects.LocalPlayer;
        if (me is null || controller is null || controller->OwnerObject is null) return;
        if (Plugin.Objects.CreateObjectReference((nint)controller->OwnerObject) is not IPlayerCharacter source || source.Address == me.Address) return;

        var targetId = options is null ? 0 : options->TargetId;
        var target = targetId == 0 ? null
            : targetId == me.GameObjectId ? "me"
            : Plugin.Objects.SearchById(targetId) switch
            {
                IPlayerCharacter player => ids.Of(player.Name.TextValue, player.HomeWorld.RowId),
                { } other => other.Name.TextValue,
                null => null,
            };
        raise("emote", new JsonObject
        {
            ["source"] = ids.Of(source.Name.TextValue, source.HomeWorld.RowId),
            ["name"] = source.Name.TextValue,
            ["world"] = PlayerIds.WorldName(source.HomeWorld.RowId),
            ["emote"] = Plugin.Sheet<Emote>().TryGetRow(emoteId, out var row) ? row.Name.ExtractText() : $"#{emoteId}",
            ["target"] = target,
            ["atMe"] = target == "me",
        });
    }
}
