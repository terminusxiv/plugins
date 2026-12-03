using System.Text.Json.Nodes;

namespace TerminusScript;

/// <summary>What one script has seen of the players and enemies around the character, within its own radius, and the
/// events that tell it what changed. Each script compares every sample against its own previous one, so a script
/// started while others run is told about everyone already there: its first events come from the same sample as all
/// the later ones, marked <c>initial</c>. This is the informer pattern (Kubernetes' client-go gives a late handler
/// "a startup batch of notifications of additions of the objects existing in the cache"), and BossMod's
/// BossModuleManager does the same for actors present when it starts.</summary>
public sealed class Sight(double radius)
{
    private readonly Dictionary<string, Nearby> players = [];
    private readonly Dictionary<string, Enemy> enemies = [];
    private bool started;

    public double Radius => radius;

    public void Observe(IReadOnlyList<Nearby> nowPlayers, IReadOnlyList<Enemy> nowEnemies, IReadOnlySet<string> dead,
        Action<string, JsonObject> raise)
    {
        var initial = !started;
        started = true;

        var present = new HashSet<string>();
        foreach (var player in nowPlayers)
        {
            if (player.Distance > radius) continue;
            present.Add(player.Id);
            if (!players.TryGetValue(player.Id, out var before)) raise("player_near", Initial(Payload(player), initial));
            else
            {
                if (before.Moving && !player.Moving) raise("player_stopped", Payload(player));
                if (before.TargetsMe != player.TargetsMe)
                    raise("targeted", new JsonObject { ["player"] = player.Id, ["name"] = player.Name, ["world"] = player.World, ["started"] = player.TargetsMe });
            }

            players[player.Id] = player;
        }

        foreach (var gone in players.Keys.Where(id => !present.Contains(id)).ToList())
        {
            var last = players[gone];
            players.Remove(gone);
            raise("player_left", new JsonObject { ["id"] = last.Id, ["name"] = last.Name, ["world"] = last.World });
        }

        present.Clear();
        foreach (var enemy in nowEnemies)
        {
            if (enemy.Distance > radius) continue;
            present.Add(enemy.Id);
            if (!enemies.TryGetValue(enemy.Id, out var before)) raise("enemy_near", Initial(Payload(enemy), initial));
            else if (before.InCombat != enemy.InCombat)
            {
                var combat = Payload(enemy);
                combat["started"] = enemy.InCombat;
                raise("enemy_combat", combat);
            }
            enemies[enemy.Id] = enemy;
        }

        foreach (var gone in enemies.Keys.Where(id => !present.Contains(id)).ToList())
        {
            var last = enemies[gone];
            enemies.Remove(gone);
            var left = Payload(last);
            left["dead"] = dead.Contains(gone);
            raise("enemy_left", left);
        }
    }

    private static JsonObject Initial(JsonObject payload, bool initial)
    {
        payload["initial"] = initial;
        return payload;
    }

    public static JsonObject Payload(Nearby near) => new()
    {
        ["id"] = near.Id,
        ["name"] = near.Name,
        ["world"] = near.World,
        ["distance"] = near.Distance,
        ["bearing"] = near.Bearing,
        ["inFrontOfMe"] = near.InFrontOfMe,
        ["facingMe"] = near.FacingMe,
        ["moving"] = near.Moving,
        ["meMoving"] = near.MeMoving,
        ["targetsMe"] = near.TargetsMe,
    };

    public static JsonObject Payload(Enemy enemy) => new()
    {
        ["id"] = enemy.Id,
        ["name"] = enemy.Name,
        ["nameId"] = enemy.NameId,
        ["baseId"] = enemy.BaseId,
        ["rank"] = enemy.Rank,
        ["level"] = enemy.Level,
        ["distance"] = enemy.Distance,
        ["hitbox"] = enemy.Hitbox,
        ["hp"] = enemy.Hp,
        ["inCombat"] = enemy.InCombat,
        ["targetable"] = enemy.Targetable,
    };
}

/// <summary>A player near the character, as one sample saw them. <c>Moving</c> turns false once they have stood still for
/// 2 s.</summary>
public sealed record Nearby(string Id, string Name, string World, double Distance, double Bearing, bool InFrontOfMe, bool FacingMe, bool Moving, bool MeMoving, bool TargetsMe, ulong GameObjectId);

/// <summary>A living enemy near the character, as one sample saw it. <c>Id</c> holds for one life of one monster; <c>BaseId</c>
/// and <c>NameId</c> say what kind it is; <c>Rank</c> is its hunt rank, null for anything that isn't a hunt mark; <c>Hitbox</c> its radius in yalms, since
/// the game measures ranges to the edge of it.</summary>
public sealed record Enemy(string Id, string Name, uint NameId, uint BaseId, string? Rank, byte Level, double Distance, double Hitbox, double Hp, bool InCombat, bool Targetable, ulong GameObjectId);
