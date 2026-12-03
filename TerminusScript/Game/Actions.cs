using System.Text.Json.Nodes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Types;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Shell;
using Lumina.Excel.Sheets;

namespace TerminusScript;

/// <summary>The game functions scripts call. Every one that would change the game starts with
/// <see cref="Caller.Require"/>. They are dry runs unless the player made the script live: they check everything a real
/// action would, then write what they would have done to the player's own chat log. Live, only motion-only emotes
/// without a target are performed, as the game's own <c>/emote motion</c> command, and the few actions on
/// <see cref="ScriptActions"/>, as their hotbar button, targeting, attacking and letting go of an enemy, and dismounting. <c>alert</c>
/// is always real: only the player sees and hears it.</summary>
public static unsafe class Actions
{
    private static readonly Dictionary<string, uint> ScriptActions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Rain Check"] = 30869,
    };

    /// <summary>The range check's answer when only facing is wrong. Its text says "Target is not in range", but the game
    /// turns the character to face the target when the action is used (auto-face), so ReAction counts only 566 as out
    /// of range and WrathCombo accepts 0 or 565 (562 is line of sight).</summary>
    private const uint NotFacing = 565;

    /// <summary>The general action that dismounts, as BossMod (ActionManagerEx) and Questionable (GameFunctions) use
    /// it; in the air it lands instead (Questionable's LandExecutor).</summary>
    private const uint Dismount = 23;


    private static readonly TimeSpan AlertEvery = TimeSpan.FromSeconds(5);
    private static readonly Dictionary<string, DateTime> lastAlert = [];

    /// <summary>The functions one script gets. <paramref name="attacks"/> are the actions it may use on an enemy: the
    /// ones the player picked in its <c>action</c> settings (<see cref="Jobs.Picked"/>), nothing else.</summary>
    public static IEnumerable<GameFunction> Functions(World world, bool live, IReadOnlySet<uint> attacks) =>
    [
        new("emote", Acts: true, (caller, arguments, _) => OnFramework(() => Emote(caller, world, arguments, live))),
        new("action", Acts: true, (caller, arguments, _) => OnFramework(() => UseAction(caller, world, arguments, live, attacks))),
        new("dismount", Acts: true, (caller, _, cancel) => Dismounting.Run(caller, world, live, cancel)),
        new("alert", Acts: false, (caller, arguments, _) => OnFramework(() => Alert(caller, arguments))),
        new("inReach", Acts: false, (_, arguments, _) => OnFramework(() => InReach(world, arguments, attacks))),
        new("target", Acts: true, (caller, arguments, _) => OnFramework(() => Target(caller, world, arguments, live))),
        new("clearTarget", Acts: true, (caller, _, _) => OnFramework(() => ClearTarget(caller, world, live))),
    ];

    /// <summary>Reads that need no permission. <c>players</c> and <c>enemies</c> look as far as the script's own radius
    /// unless asked for another, at most <see cref="Meta.MaxRadius"/>.</summary>
    public static IEnumerable<GameRead> Reads(World world, double radius) =>
    [
        new("players", arguments =>
        {
            var within = Radius(arguments, radius);
            return new JsonArray(world.Players.Where(near => near.Distance <= within).Select(near => (JsonNode)Sight.Payload(near)).ToArray());
        }),
        new("enemies", arguments =>
        {
            var within = Radius(arguments, radius);
            return new JsonArray(world.Enemies.Where(enemy => enemy.Distance <= within).Select(enemy => (JsonNode)Sight.Payload(enemy)).ToArray());
        }),
        new("currentTarget", _ => world.CurrentTarget),
        new("actionRange", arguments => ActionRow(Text(arguments, 0) ?? throw new ArgumentException("actionRange needs an action name")) is { } row
            ? row.Range
            : null),
    ];

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lumina.Excel.Sheets.Action?> actionRows =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A player action by its name, PvP versions aside; looked up once per name, since the sheet is large.</summary>
    private static Lumina.Excel.Sheets.Action? ActionRow(string name) => actionRows.GetOrAdd(name, wanted =>
        Plugin.Sheet<Lumina.Excel.Sheets.Action>().FirstOrDefault(row =>
            row.IsPlayerAction && !row.IsPvP && string.Equals(row.Name.ExtractText(), wanted, StringComparison.OrdinalIgnoreCase)) is { RowId: > 0 } found
            ? found
            : null);

    private static InvalidOperationException Refusal(uint message) =>
        new(Plugin.Sheet<LogMessage>().TryGetRow(message, out var row) ? $"the game says: {row.Text.ExtractText()}" : $"the game refuses it ({message})");

    private static double Radius(JsonArray arguments, double radius) =>
        Math.Min(arguments.Count > 0 && arguments[0] is JsonValue value && value.TryGetValue<double>(out var asked) ? asked : radius, Meta.MaxRadius);

    private static Task<JsonNode?> OnFramework(Func<JsonNode?> body) => Plugin.Framework.RunOnFrameworkThread(body);

    private static JsonNode? Emote(Caller caller, World world, JsonArray arguments, bool live)
    {
        caller.Require(Permission.Social);
        RequireReady();
        var name = Text(arguments, 0) ?? throw new ArgumentException("emote needs a name");
        var emote = Plugin.Sheet<Emote>().FirstOrDefault(row =>
            string.Equals(row.Name.ExtractText(), name, StringComparison.OrdinalIgnoreCase)
            || string.Equals(row.TextCommand.ValueNullable?.Command.ExtractText(), "/" + name.TrimStart('/'), StringComparison.OrdinalIgnoreCase));
        if (emote.RowId == 0) throw new ArgumentException($"no emote called {name}");

        var options = arguments.Count > 1 ? arguments[1] as JsonObject : null;
        var target = options?["target"]?.GetValue<string>();
        var on = target is null ? "" : $" at {Describe(world, target)}";
        var command = emote.TextCommand.ValueNullable?.Command.ExtractText();
        var silent = options?["silent"]?.GetValue<bool>() ?? true;
        var motion = silent ? " motion" : "";
        if (live && silent && target is null && command is ['/', ..])
        {
            Execute(command + " motion");
            Done(caller, $"{command} motion");
            return null;
        }

        DryRun(caller, $"would {command ?? emote.Name.ExtractText()}{motion}{on}");
        return null;
    }

    /// <summary>With a target, an attack on an enemy (<see cref="Attack"/>); without, one of <see cref="ScriptActions"/>.</summary>
    private static JsonNode? UseAction(Caller caller, World world, JsonArray arguments, bool live, IReadOnlySet<uint> attacks)
    {
        if ((arguments.Count > 1 ? arguments[1] as JsonObject : null)?["target"]?.GetValue<string>() is { } target)
            return Attack(caller, world, ActionOf(arguments), target, live, attacks);

        var name = Text(arguments, 0) ?? throw new ArgumentException("action needs a name");
        caller.Require(Permission.Social);
        RequireReady();
        if (!ScriptActions.TryGetValue(name, out var id))
            throw new ArgumentException($"{name} is not an action scripts may use; only {string.Join(", ", ScriptActions.Keys)}");

        var manager = ActionManager.Instance();
        var status = manager->GetActionStatus(ActionType.Action, id);
        if (status != 0) throw Refusal(status);

        if (!live)
        {
            DryRun(caller, $"would use {name}");
            return null;
        }

        if (!manager->UseAction(ActionType.Action, id)) throw new InvalidOperationException($"the game did not use {name}");
        Done(caller, $"used {name}");
        return null;
    }

    /// <summary>An action picked for this script on an enemy, checked as the game would: its status for that target
    /// (job, cooldown, mounted…), then range and line of sight (facing aside), each refusal in the game's own words; then
    /// used on it as its hotbar button would, when the script is live.</summary>
    private static JsonNode? Attack(Caller caller, World world, uint id, string target, bool live, IReadOnlySet<uint> attacks)
    {
        caller.Require(Permission.Combat);
        if (World.Away) throw new InvalidOperationException("the character is away (no character, cutscene or zoning)");
        var name = Picked(id, attacks);
        var enemy = world.Enemies.FirstOrDefault(near => near.Id == target) ?? throw new ArgumentException($"enemy {target} is not nearby");
        var thing = Plugin.Objects.SearchById(enemy.GameObjectId);
        if (thing is null || thing.IsDead) throw new InvalidOperationException($"{enemy.Name} {enemy.Id} is gone");

        var status = ActionManager.Instance()->GetActionStatus(ActionType.Action, id, enemy.GameObjectId);
        if (status != 0) throw Refusal(status);
        var reach = Reach(id, thing);
        if (reach is not (0 or NotFacing)) throw Refusal(reach);

        var what = $"{name} on {enemy.Name} {enemy.Id} at {enemy.Distance}y{(reach == NotFacing ? ", turning to face it" : "")}";
        if (!live)
        {
            DryRun(caller, $"would use {what}");
            return null;
        }

        if (!ActionManager.Instance()->UseAction(ActionType.Action, id, enemy.GameObjectId))
            throw new InvalidOperationException($"the game did not use {name}");
        Done(caller, $"used {what}");
        return null;
    }

    /// <summary>The action a script names, by row id (as <c>action</c> settings give it) or by name in the client's
    /// language.</summary>
    private static uint ActionOf(JsonArray arguments) => arguments.Count > 0 && arguments[0] is JsonValue value
        ? value.TryGetValue<double>(out var id) && id >= 1 && id == Math.Floor(id) ? (uint)id
        : value.TryGetValue<string>(out var name) ? ActionRow(name)?.RowId ?? throw new ArgumentException($"the game has no action called {name}")
        : throw new ArgumentException("an action is a row id or a name")
        : throw new ArgumentException("an action is a row id or a name");

    /// <summary>The action's name in the client's language, once it is known to be one the player picked.</summary>
    private static string Picked(uint id, IReadOnlySet<uint> attacks)
    {
        var name = Plugin.Sheet<Lumina.Excel.Sheets.Action>().TryGetRow(id, out var row) ? row.Name.ExtractText() : $"action {id}";
        return attacks.Contains(id) ? name : throw new ArgumentException($"{name} is not an attack the player picked for this script in /tscript");
    }

    /// <summary>The game's range and line-of-sight check of an action from the character to a target: 0 when in reach,
    /// <see cref="NotFacing"/> when only facing is wrong, else the refusal's LogMessage row.</summary>
    private static uint Reach(uint action, IGameObject thing) => ActionManager.GetActionInRangeOrLoS(action,
        (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)Plugin.Objects.LocalPlayer!.Address,
        (FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject*)thing.Address);

    /// <summary>Whether an action picked for this script would reach an enemy from here, by the same range and
    /// line-of-sight check the attack makes, facing aside; nothing else (mounted, cooldown) is asked. False when the
    /// enemy is not nearby, dead or gone. Changes nothing, so it needs no permission and spends no budget.</summary>
    private static JsonNode? InReach(World world, JsonArray arguments, IReadOnlySet<uint> attacks)
    {
        var id = ActionOf(arguments);
        var target = Text(arguments, 1) ?? throw new ArgumentException("inReach needs an action and an enemy id");
        Picked(id, attacks);
        if (World.Away || world.Enemies.FirstOrDefault(near => near.Id == target) is not { } enemy) return false;
        if (Plugin.Objects.SearchById(enemy.GameObjectId) is not { IsDead: false } thing) return false;
        return Reach(id, thing) is 0 or NotFacing;
    }

    /// <summary>The game's answer to dismounting now (0 = it would), and pressing it: <see cref="Dismounting"/>, kept
    /// out of this unsafe class because it awaits.</summary>
    internal static uint DismountStatus() => ActionManager.Instance()->GetActionStatus(ActionType.GeneralAction, Dismount);

    internal static bool PressDismount() => ActionManager.Instance()->UseAction(ActionType.GeneralAction, Dismount);

    internal static InvalidOperationException RefusalOf(uint message) => Refusal(message);

    internal static void DryRunOf(Caller caller, string what) => DryRun(caller, what);

    internal static void DoneOf(Caller caller, string what) => Done(caller, what);

    /// <summary>Tells the player: a line in their chat log and one of the 16 chat sounds (<c>&lt;se.1&gt;</c>…), as
    /// GatherBuddy's alarms play them. At most one every 5 s per script; false when held back.</summary>
    private static JsonNode? Alert(Caller caller, JsonArray arguments)
    {
        var text = Text(arguments, 0) ?? throw new ArgumentException("alert needs a text");
        var sound = (arguments.Count > 1 ? arguments[1] as JsonObject : null)?["sound"]?.GetValue<int>() ?? 1;
        if (sound is < 1 or > 16) throw new ArgumentException("alert's sound is 1 to 16, as <se.1> to <se.16>");
        var now = DateTime.UtcNow;
        if (lastAlert.TryGetValue(caller.Name, out var last) && now - last < AlertEvery)
        {
            Plugin.Log.Information($"[{caller.Name}] alert held back (one per {AlertEvery.TotalSeconds:0} s): {text}");
            return false;
        }
        lastAlert[caller.Name] = now;
        Plugin.Log.Information($"[{caller.Name}] alert: {text}");
        Plugin.Echo(text, caller.Name);
        UIGlobals.PlayChatSoundEffect((uint)sound);
        return true;
    }

    /// <summary>An enemy, by the id <c>enemies()</c> and the enemy events give, needs Combat and is targeted for
    /// real when the script is live, mounted or fighting included. Anyone else stays a dry run.</summary>
    private static JsonNode? Target(Caller caller, World world, JsonArray arguments, bool live)
    {
        var target = Text(arguments, 0) ?? throw new ArgumentException("target needs an enemy id, a player id or a name");
        if (world.Enemies.FirstOrDefault(enemy => enemy.Id == target) is not { } enemy)
        {
            if (IsEnemyId(target)) throw new ArgumentException($"enemy {target} is not nearby");
            caller.Require(Permission.Social);
            RequireReady();
            DryRun(caller, $"would target {Describe(world, target)}");
            return null;
        }

        caller.Require(Permission.Combat);
        if (World.Away) throw new InvalidOperationException("the character is away (no character, cutscene or zoning)");
        if (!live)
        {
            DryRun(caller, $"would target {enemy.Name} {enemy.Id}");
            return null;
        }

        var thing = Plugin.Objects.SearchById(enemy.GameObjectId);
        if (thing is null || thing.IsDead) throw new InvalidOperationException($"{enemy.Name} {enemy.Id} is gone");
        if (!thing.IsTargetable) throw new InvalidOperationException($"{enemy.Name} {enemy.Id} can't be targeted");
        Plugin.Targets.Target = thing;
        Done(caller, $"targeted {enemy.Name} {enemy.Id}");
        return null;
    }

    private static bool IsEnemyId(string text) => text.Length > 1 && text[0] == 'e' && text[1..].All(char.IsAsciiHexDigitLower);

    /// <summary>Letting go of an enemy needs Combat, like targeting one, and is real when the script is live; any other
    /// target stays a Social dry run.</summary>
    private static JsonNode? ClearTarget(Caller caller, World world, bool live)
    {
        if (world.CurrentTarget?.GetValue<string>() is not { } current || !IsEnemyId(current))
        {
            caller.Require(Permission.Social);
            RequireReady();
            DryRun(caller, "would clear the target");
            return null;
        }

        caller.Require(Permission.Combat);
        if (World.Away) throw new InvalidOperationException("the character is away (no character, cutscene or zoning)");
        if (!live)
        {
            DryRun(caller, $"would clear the target {current}");
            return null;
        }

        Plugin.Targets.Target = null;
        Done(caller, $"cleared the target {current}");
        return null;
    }

    private static string Describe(World world, string target) =>
        world.Players.Any(near => near.Id == target) ? $"player {target}"
        : target.StartsWith('p') && target.Length == 13 ? throw new ArgumentException($"player {target} is not nearby")
        : target;

    private static void RequireReady()
    {
        if (Plugin.Objects.LocalPlayer is null) throw new InvalidOperationException("no character is logged in");
        if (World.Busy) throw new InvalidOperationException("the character is busy (combat, cutscene, zoning, mounted or crafting)");
    }

    private static void Execute(string command)
    {
        using var text = new Utf8String(command);
        RaptureShellModule.Instance()->ExecuteCommandInner(&text, UIModule.Instance());
    }

    /// <summary>A live action that went through, in the Dalamud log: the audit trail until audit.jsonl exists.</summary>
    private static void Done(Caller caller, string what) => Plugin.Log.Information($"[{caller.Name}] {what} (live)");

    private static void DryRun(Caller caller, string what)
    {
        Plugin.Log.Information($"[{caller.Name}] {what} (dry run)");
        Plugin.Echo($"{what} (dry run)", caller.Name);
    }

    private static string? Text(JsonArray arguments, int index) =>
        index < arguments.Count && arguments[index] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}

public static class Dismounting
{
    private static readonly TimeSpan Within = TimeSpan.FromSeconds(15), Step = TimeSpan.FromMilliseconds(250);

    /// <summary>Gets off the mount, as the game's own dismount (general action 23): in the air the same action lands first,
    /// then a second one dismounts, as Questionable's LandExecutor and its unmount do. Resolves true once off the mount,
    /// false when it did not dismount: not mounted, or I am moving, since it never presses while I steer and the script
    /// asks again once I stand still. While the game says not now (mid-jump…) it waits and presses as soon as it may,
    /// for up to 15 s, then fails with the game's last refusal. A dry run says what it would do, or why the game
    /// refuses now.</summary>
    public static async Task<JsonNode?> Run(Caller caller, World world, bool live, CancellationToken cancel)
    {
        var mounted = await Plugin.Framework.RunOnFrameworkThread(() =>
        {
            caller.Require(Permission.Movement);
            if (World.Away) throw new InvalidOperationException("the character is away (no character, cutscene or zoning)");
            if (!Plugin.Condition[ConditionFlag.Mounted]) return false;
            if (live) return true;
            var status = Actions.DismountStatus();
            if (status != 0) throw Actions.RefusalOf(status);
            Actions.DryRunOf(caller, Plugin.Condition[ConditionFlag.InFlight] ? "would land and dismount" : "would dismount");
            return true;
        });
        if (!mounted || !live) return mounted;

        var until = DateTime.UtcNow + Within;
        var pressedFlying = false;
        uint refusal = 0;
        while (DateTime.UtcNow < until)
        {
            var off = await Plugin.Framework.RunOnFrameworkThread<bool?>(() =>
            {
                if (!Plugin.Condition[ConditionFlag.Mounted]) return true;
                if (world.MeMoving) return null;
                var flying = Plugin.Condition[ConditionFlag.InFlight];
                if (flying && pressedFlying) return false;
                refusal = Actions.DismountStatus();
                if (refusal == 0 && Actions.PressDismount()) pressedFlying = flying;
                return false;
            });
            if (off is null) return false;
            if (off.Value)
            {
                Actions.DoneOf(caller, "dismounted");
                return true;
            }

            await Task.Delay(Step, cancel);
        }

        throw refusal != 0 ? Actions.RefusalOf(refusal) : new InvalidOperationException($"still mounted after {Within.TotalSeconds:0} s");
    }
}
