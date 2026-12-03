using System.Numerics;
using System.Text.Json.Nodes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Objects.SubKinds;
using FFXIVClientStructs.FFXIV.Client.Graphics.Environment;
using Lumina.Excel.Sheets;
using NativeFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace TerminusScript;

/// <summary>What scripts may know about the game, sampled on the framework thread every frame, and the events raised
/// when it changes. Players and enemies are sampled out to <see cref="Meta.MaxRadius"/> and handed to the scripts, each
/// of which compares them against what it saw before (<see cref="Sight"/>); every other event is raised here. Scripts
/// read the latest sample; they never touch game memory themselves.</summary>
public sealed unsafe class World
{
    /// <summary>The 3 SS rank marks and their minions, by BNpcBase: NotoriousMonster's Rank can't tell them apart
    /// (cactbot util/gen_hunt_data.ts, Sonar HuntReader.cs).</summary>
    private static readonly uint[] SsMarks = [10422, 13775, 17732], SsMinions = [10755, 13938, 17777];

    private const long StillMilliseconds = 2000;
    private const long MeStillMilliseconds = 1000;
    private const float StillYalms = 0.05f;
    private const double FrontDegrees = 45;

    private readonly PlayerIds ids;
    private readonly Action<string, JsonObject> raise;
    private readonly System.Action observed;
    private readonly Dictionary<ulong, Seen> seen = [];
    private Dictionary<uint, string>? ranks;
    private byte weather;
    private int eorzeaHour = -1;
    private Vector3 myStillAt;
    private long myStillSince;
    private bool meMoving;

    /// <summary>Whether I have moved within the last second, as <c>state.moving</c> says.</summary>
    public bool MeMoving => meMoving;
    private ushort ornament;
    private bool? covered;

    public World(PlayerIds ids, Action<string, JsonObject> raise, System.Action observed)
    {
        this.ids = ids;
        this.raise = raise;
        this.observed = observed;
    }

    public string StateJson { get; private set; } = new JsonObject { ["loggedIn"] = false }.ToJsonString();

    public IReadOnlyList<Nearby> Players { get; private set; } = [];

    public IReadOnlyList<Enemy> Enemies { get; private set; } = [];

    /// <summary>Enemies lying dead in this sample, so a script can tell a kill from a mob walking out of its radius.</summary>
    public IReadOnlySet<string> Dead { get; private set; } = new HashSet<string>();

    public JsonNode? CurrentTarget => currentTarget is null ? null : JsonValue.Create(currentTarget);

    private string? currentTarget;

    public void Update()
    {
        var now = Environment.TickCount64;
        if (Plugin.Objects.LocalPlayer is not { } me)
        {
            StateJson = new JsonObject { ["loggedIn"] = false }.ToJsonString();
            Players = [];
            Enemies = [];
            Dead = new HashSet<string>();
            currentTarget = null;
            seen.Clear();
            return;
        }

        SampleWeatherAndTime();
        SampleMe(me, now);
        SampleOrnament(me);
        SampleCover(me);
        currentTarget = Plugin.Targets.Target switch
        {
            null => null,
            IPlayerCharacter player when player.Address == me.Address => "me",
            IPlayerCharacter player => ids.Of(player.Name.TextValue, player.HomeWorld.RowId),
            var other when IsEnemy(other) => EnemyId(other),
            var other => other.Name.TextValue,
        };
        StateJson = State(me).ToJsonString();
        SamplePlayers(me, now);
        SampleEnemies(me);
        observed();
    }

    /// <summary>No character, in a cutscene or zoning: nothing a script does can work.</summary>
    public static bool Away =>
        Plugin.Objects.LocalPlayer is null
        || Plugin.Condition[ConditionFlag.OccupiedInCutSceneEvent]
        || Plugin.Condition[ConditionFlag.WatchingCutscene]
        || Plugin.Condition[ConditionFlag.WatchingCutscene78]
        || Plugin.Condition[ConditionFlag.BetweenAreas]
        || Plugin.Condition[ConditionFlag.BetweenAreas51];

    public static bool Busy =>
        Away
        || Plugin.Condition[ConditionFlag.InCombat]
        || Plugin.Condition[ConditionFlag.Mounted]
        || Plugin.Condition[ConditionFlag.Crafting];

    /// <summary>A monster that can be fought, as TerminusMcp's Nearby tells them apart: a battle NPC that is a
    /// combatant, not a chocobo, pet or other companion.</summary>
    public static bool IsEnemy(IGameObject thing) =>
        thing.ObjectKind == ObjectKind.BattleNpc && thing.SubKind == (byte)BattleNpcSubKind.Combatant;

    /// <summary>An enemy's id: its game object id, which holds for as long as that monster lives; the next spawn gets
    /// a new one.</summary>
    public static string EnemyId(IGameObject thing) => $"e{thing.GameObjectId:x}";

    private JsonObject State(IPlayerCharacter me)
    {
        var territory = Plugin.ClientState.TerritoryType;
        return new JsonObject
        {
            ["loggedIn"] = true,
            ["territoryId"] = territory,
            ["territory"] = Plugin.Sheet<TerritoryType>().TryGetRow(territory, out var row) ? row.PlaceName.Value.Name.ExtractText() : null,
            ["job"] = Jobs.Key(me.ClassJob.RowId),
            ["weather"] = WeatherName(weather),
            ["eorzeaHour"] = eorzeaHour,
            ["inCombat"] = Plugin.Condition[ConditionFlag.InCombat],
            ["mounted"] = Plugin.Condition[ConditionFlag.Mounted],
            ["busy"] = Busy,
            ["moving"] = meMoving,
            ["mode"] = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)me.Address)->Mode.ToString(),
            ["emote"] = MyEmote(me),
            ["ornament"] = OrnamentName(ornament),
            ["coveredFromRain"] = covered,
            ["position"] = new JsonObject { ["x"] = Math.Round(me.Position.X, 2), ["y"] = Math.Round(me.Position.Y, 2), ["z"] = Math.Round(me.Position.Z, 2) },
        };
    }

    private static string? MyEmote(IPlayerCharacter me)
    {
        var id = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)me.Address)->EmoteController.EmoteId;
        return id == 0 ? null : Plugin.Sheet<Emote>().TryGetRow(id, out var row) ? row.Name.ExtractText() : $"#{id}";
    }

    private void SampleMe(IPlayerCharacter me, long now)
    {
        if (Vector3.Distance(myStillAt, me.Position) > StillYalms)
        {
            myStillAt = me.Position;
            myStillSince = now;
        }

        var moving = now - myStillSince < MeStillMilliseconds;
        if (moving == meMoving) return;
        meMoving = moving;
        raise("me", new JsonObject { ["moving"] = moving });
    }

    private void SampleWeatherAndTime()
    {
        var env = EnvManager.Instance();
        if (env is not null && env->ActiveWeather != weather)
        {
            var previous = weather;
            weather = env->ActiveWeather;
            if (previous != 0) raise("weather", new JsonObject { ["previous"] = WeatherName(previous), ["current"] = WeatherName(weather) });
        }

        var hour = (int)(NativeFramework.Instance()->ClientTime.EorzeaTime / 3600 % 24);
        if (hour == eorzeaHour) return;
        var first = eorzeaHour < 0;
        eorzeaHour = hour;
        if (!first) raise("eorzea_hour", new JsonObject { ["hour"] = hour });
    }

    private void SampleOrnament(IPlayerCharacter me)
    {
        var current = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)me.Address)->OrnamentData.OrnamentId;
        if (current == ornament) return;
        var previous = ornament;
        ornament = current;
        raise("ornament", new JsonObject { ["previous"] = OrnamentName(previous), ["current"] = OrnamentName(current) });
    }

    private void SampleCover(IPlayerCharacter me)
    {
        var drawObject = ((FFXIVClientStructs.FFXIV.Client.Game.Character.Character*)me.Address)->GameObject.DrawObject;
        bool? current = drawObject == null ? null : drawObject->IsCoveredFromRain;
        if (current == covered) return;
        covered = current;
        raise("cover", new JsonObject { ["covered"] = current });
    }

    private static string? OrnamentName(ushort id) =>
        id == 0 ? null : Plugin.Sheet<Ornament>().TryGetRow(id, out var row) ? row.Singular.ExtractText() : $"#{id}";

    private static string? WeatherName(byte id) =>
        id != 0 && Plugin.Sheet<Weather>().TryGetRow(id, out var row) ? row.Name.ExtractText() : null;

    /// <summary>Players within <see cref="Meta.MaxRadius"/>. How long each has stood still is kept here, per player,
    /// so every script agrees on who is moving; <c>moving</c> turns false once a player has been still for 2 s.</summary>
    private void SamplePlayers(IPlayerCharacter me, long now)
    {
        var present = new HashSet<ulong>();
        var nearby = new List<Nearby>();
        foreach (var thing in Plugin.Objects)
        {
            if (thing is not IPlayerCharacter player || player.Address == me.Address) continue;
            var distance = Vector3.Distance(me.Position, player.Position);
            if (distance > Meta.MaxRadius) continue;

            var key = player.GameObjectId;
            present.Add(key);
            if (!seen.TryGetValue(key, out var before))
                before = seen[key] = new Seen(ids.Of(player.Name.TextValue, player.HomeWorld.RowId), player.Name.TextValue,
                    PlayerIds.WorldName(player.HomeWorld.RowId), player.Position, now);
            else if (Vector3.Distance(before.StillAt, player.Position) > StillYalms)
            {
                before.StillAt = player.Position;
                before.StillSince = now;
            }

            var bearing = Degrees(MathF.Atan2(player.Position.X - me.Position.X, player.Position.Z - me.Position.Z));
            var back = Degrees(MathF.Atan2(me.Position.X - player.Position.X, me.Position.Z - player.Position.Z));
            nearby.Add(new Nearby(before.Id, before.Name, before.World, Math.Round(distance, 1), Math.Round(bearing),
                InFrontOfMe: Math.Abs(Difference(Degrees(me.Rotation), bearing)) <= FrontDegrees,
                FacingMe: Math.Abs(Difference(Degrees(player.Rotation), back)) <= FrontDegrees,
                Moving: now - before.StillSince < StillMilliseconds, meMoving,
                TargetsMe: player.TargetObjectId == me.GameObjectId, player.GameObjectId));
        }

        foreach (var gone in seen.Keys.Where(key => !present.Contains(key)).ToList()) seen.Remove(gone);
        nearby.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        Players = nearby;
    }

    /// <summary>Living enemies within <see cref="Meta.MaxRadius"/>, nearest first, and the ids of the dead ones.
    /// <c>inCombat</c> is the monster's own flag, which the server sets when it gains aggro on anyone: how a script sees
    /// someone else pull it.</summary>
    private void SampleEnemies(IPlayerCharacter me)
    {
        var dead = new HashSet<string>();
        var nearby = new List<Enemy>();
        foreach (var thing in Plugin.Objects)
        {
            if (!IsEnemy(thing) || thing is not ICharacter enemy) continue;
            if (enemy.IsDead)
            {
                dead.Add(EnemyId(enemy));
                continue;
            }

            var distance = Vector3.Distance(me.Position, enemy.Position);
            if (distance > Meta.MaxRadius) continue;
            nearby.Add(new Enemy(
                EnemyId(enemy), enemy.Name.TextValue, enemy.NameId, enemy.BaseId, Rank(enemy.BaseId), enemy.Level, Math.Round(distance, 1),
                Math.Round(enemy.HitboxRadius, 1),
                enemy.MaxHp == 0 ? 0 : Math.Round(100.0 * enemy.CurrentHp / enemy.MaxHp, 1),
                enemy.StatusFlags.HasFlag(StatusFlags.InCombat), enemy.IsTargetable, enemy.GameObjectId));
        }

        nearby.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        Enemies = nearby;
        Dead = dead;
    }

    /// <summary>The hunt rank of a monster, by its BNpcBase: NotoriousMonster's Rank 3 is S, 2 is A, anything else B
    /// (cactbot util/gen_hunt_data.ts, Sonar HuntReader.cs); SS marks and minions by their known ids. Null for
    /// anything that isn't a hunt mark.</summary>
    private string? Rank(uint baseId)
    {
        if (ranks is null)
        {
            ranks = [];
            foreach (var row in Plugin.Sheet<NotoriousMonster>())
                if (row.BNpcBase.RowId != 0) ranks[row.BNpcBase.RowId] = row.Rank switch { 3 => "S", 2 => "A", _ => "B" };
            foreach (var id in SsMarks) ranks[id] = "SS";
            foreach (var id in SsMinions) ranks[id] = "SS minion";
        }

        return ranks.GetValueOrDefault(baseId);
    }

    private static double Degrees(float radians) => radians * 180 / Math.PI;

    private static double Difference(double a, double b) => (a - b + 540) % 360 - 180;

    private sealed class Seen(string id, string name, string world, Vector3 at, long since)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public string World { get; } = world;
        public Vector3 StillAt { get; set; } = at;
        public long StillSince { get; set; } = since;
    }
}
