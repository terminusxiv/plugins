using System.Diagnostics;
using System.Text.Json.Nodes;
using TerminusScript;

var fast = new ScriptLimits
{
    HandlerDeadline = TimeSpan.FromSeconds(1),
    MinEvery = TimeSpan.FromMilliseconds(100),
    RestartDelay = TimeSpan.FromMilliseconds(300),
};

if (args.Length > 0)
{
    const string limsa = """{"loggedIn":true,"territoryId":129,"territory":"Limsa Lominsa Lower Decks","busy":false,"job":"WAR","mounted":true}""";
    foreach (var path in args)
    {
        var meta = Meta.Read(File.ReadAllText(path));
        Console.WriteLine($"{path}: {meta.Name}, permissions [{string.Join(", ", meta.Permissions.Keys)}], {meta.ActsPerMinute} acts/min");
        var emote = new GameFunction("emote", true, (caller, arguments, _) =>
        {
            caller.Require(Permission.Social);
            Console.WriteLine($"  would emote {arguments.ToJsonString()}");
            return Task.FromResult<JsonNode?>(null);
        });
        JsonObject Player(bool meMoving) => new() { ["id"] = "p0123456789ab", ["distance"] = 3.0, ["inFrontOfMe"] = true, ["moving"] = false, ["meMoving"] = meMoving };
        var players = new GameRead("players", _ => new JsonArray(Player(meMoving: false)));
        var fighting = false;
        var spriteDistance = 3.6;
        var mounted = true;
        string? targeted = null;
        JsonObject Sprite() => new() { ["id"] = "e400012ab", ["name"] = "Lightning Sprite", ["nameId"] = 135, ["baseId"] = 118, ["rank"] = null, ["level"] = 14, ["distance"] = spriteDistance, ["hitbox"] = 0.5, ["hp"] = fighting ? 80.0 : 100.0, ["inCombat"] = fighting, ["targetable"] = true };
        var enemies = new GameRead("enemies", _ => new JsonArray(Sprite()));
        var currentTarget = new GameRead("currentTarget", _ => targeted);
        var target = new GameFunction("target", true, (caller, arguments, _) =>
        {
            caller.Require(Permission.Combat);
            targeted = arguments[0]!.GetValue<string>();
            Console.WriteLine($"  would target {targeted}");
            return Task.FromResult<JsonNode?>(null);
        });
        GameFunction Fake(string name, Permission? needs, JsonNode? result = null) => new(name, needs is not null, (caller, arguments, _) =>
        {
            if (needs is { } permission) caller.Require(permission);
            Console.WriteLine($"  would {name} {arguments.ToJsonString()}");
            return Task.FromResult(result);
        });
        var range = new GameRead("actionRange", _ => 20);
        var inReach = new GameFunction("inReach", false, (_, _, _) => Task.FromResult<JsonNode?>(spriteDistance - 0.5 <= 20));
        var clearTarget = new GameFunction("clearTarget", true, (caller, _, _) =>
        {
            caller.Require(Permission.Combat);
            Console.WriteLine($"  would clear the target {targeted}");
            targeted = null;
            return Task.FromResult<JsonNode?>(null);
        });
        using var probe = Probe.Start(File.ReadAllText(path), grants: [.. meta.Permissions.Keys],
            functions: [emote, target, Fake("action", Permission.Combat), new GameFunction("dismount", true, (caller, _, _) =>
            {
                caller.Require(Permission.Movement);
                Console.WriteLine($"  would dismount{(mounted ? "" : " (not mounted)")}");
                var was = mounted;
                mounted = false;
                return Task.FromResult<JsonNode?>(was);
            }), Fake("alert", null, true), inReach, clearTarget],
            reads: [players, enemies, currentTarget, range], state: () => limsa.Replace("\"mounted\":true", $"\"mounted\":{(mounted ? "true" : "false")}"));
        probe.Runtime.Raise("player_near", new JsonObject { ["id"] = "p0123456789ab", ["distance"] = 8.0, ["inFrontOfMe"] = false, ["moving"] = true, ["meMoving"] = true });
        Console.WriteLine("  they stop in front of me while I walk, then I stop");
        probe.Runtime.Raise("player_stopped", Player(meMoving: true));
        probe.Runtime.Raise("me", new JsonObject { ["moving"] = false });
        probe.Runtime.Raise("emote", new JsonObject { ["source"] = "p0123456789ab", ["emote"] = "Wave", ["atMe"] = true });
        Console.WriteLine("  I target a sprite 30y away; it is pulled out of reach, walks to 10y, then the target is dropped and it dies");
        spriteDistance = 30;
        probe.Runtime.Raise("enemy_near", Sprite());
        targeted = "e400012ab";
        fighting = true;
        var pulled = Sprite();
        pulled["started"] = true;
        probe.Runtime.Raise("enemy_combat", pulled);
        await Task.Delay(5800);
        spriteDistance = 10;
        await Task.Delay(1000);
        targeted = null;
        await Task.Delay(5500);
        var left = Sprite();
        left["dead"] = true;
        probe.Runtime.Raise("enemy_left", left);
        await Task.Delay(500);
        foreach (var line in probe.Logs) Console.WriteLine($"  log: {line}");
        foreach (var failure in probe.Failures) Console.WriteLine($"  FAILED: {failure}");
    }

    return 0;
}

var checks = new List<(string Name, Func<Task<string?>> Run)>
{
    ("meta: reads name, permissions and budget", () => Pure(() =>
    {
        var meta = Meta.Read("""meta({ name: "greeter", description: "d", permissions: { Social: "wave" }, actsPerMinute: 12 });""");
        return meta is { Name: "greeter", ActsPerMinute: 12 } && meta.Permissions[Permission.Social] == "wave" ? null : $"read {meta}";
    })),
    ("meta: refuses a script not starting with meta", () => Refuses("""on("x", () => {}); meta({ name: "late" });""")),
    ("meta: refuses an unknown permission", () => Refuses("""meta({ name: "a", permissions: { Teleport: "x" } });""")),
    ("meta: refuses computed values", () => Refuses("""meta({ name: "a" + "b" });""")),
    ("meta: radius defaults to 30 and refuses more than 100", async () =>
        Meta.Read("""meta({ name: "a" });""").Radius == 30 && Meta.Read("""meta({ name: "a", radius: 50 });""").Radius == 50
            ? await Refuses("""meta({ name: "a", radius: 101 });""") : "radius not read"),

    ("sight: a script started late hears of everyone already there, marked initial", () => Pure(() =>
    {
        var events = Watch(new Sight(30), [PlayerAt("p1", 5), PlayerAt("p2", 20)], [MobAt("e1", 10)]);
        return Events(events) == "player_near p1 initial, player_near p2 initial, enemy_near e1 initial" ? null : Events(events);
    })),
    ("sight: its radius bounds near and left", () => Pure(() =>
    {
        var sight = new Sight(10);
        Watch(sight, [PlayerAt("p1", 5), PlayerAt("p2", 20)], []);
        var events = Watch(sight, [PlayerAt("p1", 15), PlayerAt("p2", 8)], []);
        return Events(events) == "player_near p2, player_left p1" ? null : Events(events);
    })),
    ("sight: an enemy walking out of the radius is not dying", () => Pure(() =>
    {
        var sight = new Sight(30);
        Watch(sight, [], [MobAt("e1", 10), MobAt("e2", 40)]);
        var events = Watch(sight, [], [MobAt("e1", 35), MobAt("e2", 25)]);
        return Events(events) == "enemy_near e2, enemy_left e1 alive" ? null : Events(events);
    })),
    ("sight: a pull and a kill", () => Pure(() =>
    {
        var sight = new Sight(30);
        Watch(sight, [], [MobAt("e1", 10)]);
        var pulled = Watch(sight, [], [MobAt("e1", 10, inCombat: true)]);
        var again = Watch(sight, [], [MobAt("e1", 10, inCombat: true)]);
        var killed = Watch(sight, [], [], dead: ["e1"]);
        return Events(pulled) == "enemy_combat e1 started" && again.Count == 0 && Events(killed) == "enemy_left e1 dead"
            ? null : $"{Events(pulled)} | {Events(again)} | {Events(killed)}";
    })),
    ("sight: a player stops and targets me", () => Pure(() =>
    {
        var sight = new Sight(30);
        Watch(sight, [PlayerAt("p1", 5, moving: true)], []);
        var events = Watch(sight, [PlayerAt("p1", 5, moving: false, targetsMe: true)], []);
        return Events(events) == "player_stopped p1, targeted p1 started" ? null : Events(events);
    })),

    ("limit: an endless loop is stopped and the engine restarts", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "loop" }); log("built"); while (true) {}""", limits: fast);
        await probe.Until(() => probe.Failures.Count(f => f.Restarts) >= 2, "two restarts");
        return probe.Logs.Count(line => line == "built") >= 2 && probe.Failures[0].Reason.StartsWith("statement limit")
            ? null : $"failures {Show(probe.Failures)}";
    }),
    ("limit: try/catch cannot catch the statement limit", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "sly" }); try { while (true) {} } catch (e) { log("caught"); }""", limits: fast);
        await probe.Until(() => probe.Failures.Count > 0, "a failure");
        await Task.Delay(100);
        return probe.Logs.Contains("caught") ? "the script caught it" : null;
    }),
    ("limit: an allocation bomb is stopped", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "bomb" }); try { const a = []; for (;;) a.push(new Array(100000).fill(7)); } catch (e) { log("caught"); }""", limits: fast);
        await probe.Until(() => probe.Failures.Count > 0, "a failure");
        return probe.Logs.Contains("caught") ? "the script caught it" : probe.Failures[0].Restarts ? null : Show(probe.Failures);
    }),
    ("limit: deep recursion is stopped", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "deep" }); function f(n) { return f(n + 1) + 1; } f(0);""", limits: fast);
        await probe.Until(() => probe.Failures.Count > 0, "a failure");
        return null;
    }),
    ("limit: one turn may not run past the time limit", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "slow" }); const end = Date.now() + 5000; let x = 0; while (Date.now() < end) { x++; }""",
            limits: fast with { StatementsPerTurn = int.MaxValue, MemoryPerTurn = long.MaxValue });
        await probe.Until(() => probe.Failures.Count > 0, "a failure", seconds: 3);
        return probe.Failures[0].Reason.StartsWith("time limit") ? null : Show(probe.Failures);
    }),
    ("limit: a handler awaiting past its deadline fails and restarts", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "late" }); on("ping", async () => { await sleep(5000); log("woke"); });""", limits: fast);
        await probe.Ready();
        probe.Runtime.Raise("ping", []);
        await probe.Until(() => probe.Failures.Count > 0, "a failure", seconds: 4);
        return probe.Failures[0].Reason.Contains("ran longer") && probe.Failures[0].Restarts ? null : Show(probe.Failures);
    }),
    ("limit: no access to .NET or string compilation", async () =>
    {
        using var probe = Probe.Start("""
            meta({ name: "escape" });
            log(typeof System, typeof importNamespace, typeof clr);
            try { eval("1"); log("eval ran"); } catch (e) { log("eval refused"); }
            try { new Function("return 1")(); log("Function ran"); } catch (e) { log("Function refused"); }
            """);
        await probe.Ready();
        return probe.Logs.SequenceEqual(["undefined undefined undefined", "eval refused", "Function refused"]) ? null : string.Join(" | ", probe.Logs);
    }),
    ("limit: at most 16 pending tasks", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "many" }); for (let i = 0; i < 17; i++) task(async () => { await sleep(2000); });""", limits: fast);
        await probe.Until(() => probe.Failures.Count > 0, "a failure");
        return probe.Failures[0].Reason.Contains("at most 16") && !probe.Failures[0].Restarts ? null : Show(probe.Failures);
    }),
    ("limit: at most 8 timers", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "clocks" }); for (let i = 0; i < 9; i++) every(1, () => {});""", limits: fast);
        await probe.Until(() => probe.Failures.Count > 0, "a failure");
        return probe.Failures[0].Reason.Contains("at most 8") ? null : Show(probe.Failures);
    }),
    ("limit: every refuses intervals under the minimum", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "fast" }); every(0.01, () => {});""", limits: fast);
        await probe.Until(() => probe.Failures.Count > 0, "a failure");
        return probe.Failures[0].Reason.Contains("at most once per") ? null : Show(probe.Failures);
    }),
    ("limit: events beyond the queue bound are dropped and counted", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "busy" }); const end = Date.now() + 300; while (Date.now() < end) {}""",
            limits: fast with { MaxQueuedEvents = 4, StatementsPerTurn = int.MaxValue });
        for (var i = 0; i < 10; i++) probe.Runtime.Raise("ping", []);
        await probe.Ready();
        return probe.Runtime.DroppedEvents >= 6 ? null : $"dropped {probe.Runtime.DroppedEvents}";
    }),

    ("async: a sleeping handler doesn't hold the script", async () =>
    {
        using var probe = Probe.Start("""
            meta({ name: "overlap" });
            on("ping", async ({ n }) => {
              log(`start ${n}`);
              if (n === 1) after(250, () => log("timer"));
              await sleep(n === 1 ? 500 : 100);
              log(`end ${n}`);
            });
            """, limits: fast);
        await probe.Ready();
        probe.Runtime.Raise("ping", new JsonObject { ["n"] = 1 });
        probe.Runtime.Raise("ping", new JsonObject { ["n"] = 2 });
        await probe.Until(() => probe.Logs.Contains("end 1"), "both handlers");
        return probe.Logs.SequenceEqual(["start 1", "start 2", "end 2", "timer", "end 1"]) ? null : string.Join(" | ", probe.Logs);
    }),
    ("async: every repeats and cancel stops it", async () =>
    {
        using var probe = Probe.Start("""
            meta({ name: "tick" });
            let n = 0;
            const h = every(0.1, () => { n++; log(`tick ${n}`); if (n === 3) h.cancel(); });
            """, limits: fast);
        await probe.Until(() => probe.Logs.Contains("tick 3"), "three ticks");
        await Task.Delay(400);
        return probe.Logs.Count == 3 ? null : string.Join(" | ", probe.Logs);
    }),
    ("async: an expect set before an action sees an event raised during it", async () =>
    {
        Probe? self = null;
        var echo = new GameFunction("emote", true, (caller, _, _) =>
        {
            caller.Require(Permission.Social);
            self!.Runtime.Raise("echo", new JsonObject { ["n"] = 1, ["text"] = "You wave." });
            return Task.FromResult<JsonNode?>(null);
        });
        using var probe = self = Probe.Start("""
            meta({ name: "pexpect", permissions: { Social: "wave" } });
            task(async () => {
              const byFields = expect("echo", { n: 1 }, 2000);
              const byRegExp = expect("echo", /wave/, 2000);
              const byFunction = expect("echo", e => e.n === 1, 2000);
              const never = expect("echo", { n: 2 }, 200);
              await emote("Wave");
              log([await byFields, await byRegExp, await byFunction].map(e => e && e.n).join(","), await never);
            });
            """, grants: [Permission.Social], functions: [echo]);
        await probe.Until(() => probe.Logs.Count > 0, "the log");
        return probe.Logs[0] == "1,1,1 null" ? null : string.Join(" | ", probe.Logs) + Show(probe.Failures);
    }),
    ("async: a rejected handler is a counted failure, the script keeps running", async () =>
    {
        using var probe = Probe.Start("""
            meta({ name: "oops" });
            on("ping", async () => { await sleep(10); throw new Error("boom"); });
            every(0.1, () => log("alive"));
            """, limits: fast);
        await probe.Ready();
        probe.Runtime.Raise("ping", []);
        await probe.Until(() => probe.Failures.Count > 0, "a failure");
        var alive = probe.Logs.Count;
        await Task.Delay(300);
        return probe.Failures[0] is { Counts: true, Restarts: false } && probe.Failures[0].Reason.Contains("boom") && probe.Logs.Count > alive
            ? null : Show(probe.Failures);
    }),

    ("reads: state is fresh each turn and reads return at once", async () =>
    {
        var zone = "Limsa";
        var players = new GameRead("players", _ => new JsonArray(new JsonObject { ["id"] = "p1" }, new JsonObject { ["id"] = "p2" }));
        using var probe = Probe.Start("""
            meta({ name: "reader" });
            log(state.territory, players().length);
            on("ping", async () => { await sleep(10); log(state.territory); });
            """, reads: [players], state: () => $$"""{"territory":"{{zone}}"}""");
        await probe.Until(() => probe.Logs.Count >= 1, "the first line");
        zone = "Gridania";
        probe.Runtime.Raise("ping", []);
        await probe.Until(() => probe.Logs.Count >= 2, "the second line");
        return probe.Logs.SequenceEqual(["Limsa 2", "Gridania"]) ? null : string.Join(" | ", probe.Logs);
    }),
    ("permission: undeclared, declared but not granted, granted", async () =>
    {
        var travel = new GameFunction("teleport", true, (caller, _, _) => { caller.Require(Permission.Travel); return Task.FromResult<JsonNode?>("went"); });
        var emote = new GameFunction("emote", true, (caller, _, _) => { caller.Require(Permission.Social); return Task.FromResult<JsonNode?>("waved"); });
        using var probe = Probe.Start("""
            meta({ name: "asker", permissions: { Social: "wave", Movement: "walk" } });
            task(async () => {
              try { await teleport("Limsa"); } catch (e) { log(e.name, e.message); }
              log(await emote("Wave"));
              log(granted("Social"), granted("Movement"), granted("Travel"));
            });
            on("go", async () => { await teleport("Limsa"); });
            """, grants: [Permission.Social], functions: [travel, emote]);
        await probe.Until(() => probe.Logs.Count >= 3, "three lines");
        probe.Runtime.Raise("go", []);
        await probe.Until(() => probe.Logs.Count >= 4, "the unhandled one logged");
        string[] expected =
        [
            "PermissionError asker must declare Travel in meta.permissions",
            "waved",
            "true false false",
            "handler for go: asker must declare Travel in meta.permissions",
        ];
        return probe.Logs.SequenceEqual(expected) && probe.Failures.Count == 0 ? null : string.Join(" | ", probe.Logs) + Show(probe.Failures);
    }),
    ("permission: the action budget refuses beyond actsPerMinute", async () =>
    {
        var emote = new GameFunction("emote", true, (caller, _, _) => { caller.Require(Permission.Social); return Task.FromResult<JsonNode?>(null); });
        using var probe = Probe.Start("""
            meta({ name: "spam", permissions: { Social: "wave" }, actsPerMinute: 2 });
            task(async () => { for (let i = 0; i < 3; i++) { await emote("Wave"); log(`waved ${i}`); } });
            """, grants: [Permission.Social], functions: [emote]);
        await probe.Until(() => probe.Failures.Count > 0, "a failure");
        return probe.Logs.SequenceEqual(["waved 0", "waved 1"]) && probe.Failures[0].Reason.Contains("action budget") ? null : string.Join(" | ", probe.Logs) + Show(probe.Failures);
    }),

    ("data: store persists across runtimes and refuses oversized values", async () =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"terminusscript-check-{Guid.NewGuid():N}.json");
        try
        {
            using (var first = Probe.Start("""
                meta({ name: "counter" });
                store.set("greeted/2026-11-02", { abc: 2 });
                try { store.set("big", "x".repeat(600000)); } catch (e) { log("too big"); }
                log(store.keys("greeted/").join(","));
                """, storePath: path))
                await first.Until(() => first.Logs.Count >= 2, "two lines");

            using var second = Probe.Start("""meta({ name: "counter" }); log(store.get("greeted/2026-11-02").abc, store.get("big"));""", storePath: path);
            await second.Until(() => second.Logs.Count >= 1, "a line");
            return second.Logs[0] == "2 undefined" ? null : string.Join(" | ", second.Logs);
        }
        finally
        {
            File.Delete(path);
        }
    }),
    ("settings: meta reads each type, with the key as the default label", () => Pure(() =>
    {
        var meta = Meta.Read("""
            meta({ name: "s", settings: {
              on: { type: "bool", default: true },
              every: { label: "Every (s)", type: "number", default: 5, min: 1, max: 60, whole: true },
              offset: { type: "number", default: -2.5 },
              greeting: { type: "text", default: "hi", description: "said first" },
              mood: { type: "choice", choices: ["calm", "busy"], default: "busy" },
            } });
            """);
        var s = meta.Settings;
        return s.Count == 5 && s[0] is { Key: "on", Label: "on", Type: "bool" } && s[1] is { Label: "Every (s)", Min: 1, Max: 60, Whole: true }
            && s[2].Default.GetValue<double>() == -2.5 && s[3].Description == "said first" && s[4].Choices is ["calm", "busy"]
            ? null : $"read {string.Join("; ", s)}";
    })),
    ("settings: meta refuses an unknown type", () => Refuses("""meta({ name: "a", settings: { x: { type: "colour", default: "red" } } });""")),
    ("settings: meta refuses a missing default", () => Refuses("""meta({ name: "a", settings: { x: { type: "bool" } } });""")),
    ("settings: meta refuses a default out of range", () => Refuses("""meta({ name: "a", settings: { x: { type: "number", default: 0, min: 1 } } });""")),
    ("settings: meta refuses a fraction where a whole number is asked", () => Refuses("""meta({ name: "a", settings: { x: { type: "number", default: 1.5, whole: true } } });""")),
    ("settings: meta refuses a choice default not among the choices", () => Refuses("""meta({ name: "a", settings: { x: { type: "choice", choices: ["a"], default: "b" } } });""")),
    ("settings: a sound is a whole number from 1 to 16", () => Pure(() =>
    {
        var sound = Meta.Read("""meta({ name: "a", settings: { s: { type: "sound", default: 6 } } });""").Settings[0];
        return sound.Accept(16) is not null && sound.Accept(0) is null && sound.Accept(17) is null && sound.Accept(2.5) is null ? null : "accepted a wrong sound";
    })),
    ("settings: meta refuses a sound out of 1 to 16", () => Refuses("""meta({ name: "a", settings: { s: { type: "sound", default: 17 } } });""")),
    ("settings: an action per job reads row ids keyed by job, and refuses anything else", () => Pure(() =>
    {
        var opener = Meta.Read("""meta({ name: "a", settings: { o: { type: "action", perJob: true, default: { PLD: 24, BST: 44880 } } } });""").Settings[0];
        var none = Meta.Read("""meta({ name: "a", settings: { o: { type: "action", perJob: true } } });""").Settings[0];
        return opener.Default.ToJsonString() == """{"PLD":24,"BST":44880}""" && none.Default.ToJsonString() == "{}"
            && opener.Accept(JsonNode.Parse("""{"WAR":46}""")) is not null
            && opener.Accept(JsonNode.Parse("""{"war":46}""")) is null && opener.Accept(JsonNode.Parse("""{"WAR":4.5}""")) is null
            && opener.Accept(JsonNode.Parse("46")) is null
            ? null : $"default {opener.Default.ToJsonString()}";
    })),
    ("settings: meta refuses an action that is not per job", () => Refuses("""meta({ name: "a", settings: { o: { type: "action", default: { PLD: 24 } } } });""")),
    ("settings: meta refuses perJob on anything but an action", () => Refuses("""meta({ name: "a", settings: { o: { type: "number", perJob: true, default: 1 } } });""")),
    ("settings: meta refuses bounds on a text", () => Refuses("""meta({ name: "a", settings: { x: { type: "text", default: "", max: 3 } } });""")),
    ("settings: a stored value that still fits wins, one that no longer fits reads as the default", () => Pure(() =>
    {
        var meta = Meta.Read("""meta({ name: "a", settings: { n: { type: "number", default: 5, max: 10 }, c: { type: "choice", choices: ["x", "y"], default: "x" }, b: { type: "bool", default: false } } });""");
        var values = Setting.Resolve(meta.Settings, new Dictionary<string, string> { ["n"] = "7", ["c"] = "\"gone\"", ["b"] = "not json" });
        return values.ToJsonString() == """{"n":7,"c":"x","b":false}""" ? null : values.ToJsonString();
    })),
    ("settings: the script reads them from a frozen settings object", async () =>
    {
        using var probe = Probe.Start("""
            meta({ name: "a", settings: { n: { type: "number", default: 5 } } });
            log(`n=${settings.n}`);
            try { settings.n = 1; } catch (e) { log("frozen"); }
            """, settings: """{"n":8}""");
        await probe.Until(() => probe.Logs.Count >= 2, "two lines");
        return probe.Logs is ["n=8", "frozen"] ? null : string.Join(" | ", probe.Logs);
    }),
    ("data: long log lines are cut", async () =>
    {
        using var probe = Probe.Start("""meta({ name: "chatty" }); log("y".repeat(10000));""");
        await probe.Until(() => probe.Logs.Count > 0, "a line");
        return probe.Logs[0].Length == 4097 ? null : $"length {probe.Logs[0].Length}";
    }),
    ("stop: disposing ends a busy script quickly", async () =>
    {
        var probe = Probe.Start("""meta({ name: "busy" }); every(0.1, async () => { await sleep(50); });""", limits: fast);
        await Task.Delay(300);
        var clock = Stopwatch.StartNew();
        probe.Dispose();
        return clock.ElapsedMilliseconds < 1000 ? null : $"took {clock.ElapsedMilliseconds} ms";
    }),
};

var failedChecks = 0;
foreach (var (name, run) in checks)
{
    string? problem;
    try
    {
        problem = await run();
    }
    catch (Exception e)
    {
        problem = e.ToString();
    }

    Console.WriteLine(problem is null ? $"PASS  {name}" : $"FAIL  {name}\n      {problem}");
    if (problem is not null) failedChecks++;
}

Console.WriteLine($"{checks.Count - failedChecks}/{checks.Count} passed");
return failedChecks == 0 ? 0 : 1;

static Task<string?> Pure(Func<string?> check) => Task.FromResult(check());

static Nearby PlayerAt(string id, double distance, bool moving = false, bool targetsMe = false) =>
    new(id, id, "World", distance, 0, false, false, moving, false, targetsMe, 0);

static Enemy MobAt(string id, double distance, bool inCombat = false) =>
    new(id, "Mob", 1, 2, null, 10, distance, 0.5, inCombat ? 90 : 100, inCombat, true, 0);

static List<(string Kind, JsonObject Payload)> Watch(Sight sight, Nearby[] players, Enemy[] enemies, string[]? dead = null)
{
    var events = new List<(string, JsonObject)>();
    sight.Observe(players, enemies, (dead ?? []).ToHashSet(), (kind, payload) => events.Add((kind, payload)));
    return events;
}

static string Events(List<(string Kind, JsonObject Payload)> events) => string.Join(", ", events.Select(e =>
    $"{e.Kind} {e.Payload["id"] ?? e.Payload["player"]}"
    + (e.Payload["initial"]?.GetValue<bool>() == true ? " initial" : "")
    + (e.Payload["started"] is { } started ? started.GetValue<bool>() ? " started" : " ended" : "")
    + (e.Payload["dead"] is { } dead ? dead.GetValue<bool>() ? " dead" : " alive" : "")));

static Task<string?> Refuses(string source)
{
    try
    {
        Meta.Read(source);
        return Task.FromResult<string?>("accepted");
    }
    catch (FormatException)
    {
        return Task.FromResult<string?>(null);
    }
}

static string Show(IEnumerable<ScriptFailure> failures) => " failures: " + string.Join(" | ", failures);

sealed class Probe : IDisposable
{
    public readonly List<string> Logs = [];
    public readonly List<ScriptFailure> Failures = [];
    public ScriptRuntime Runtime { get; private set; } = null!;
    private readonly string? temporaryStore;

    private Probe(string? temporaryStore) => this.temporaryStore = temporaryStore;

    public static Probe Start(
        string source,
        ScriptLimits? limits = null,
        Permission[]? grants = null,
        GameFunction[]? functions = null,
        string? storePath = null,
        GameRead[]? reads = null,
        Func<string>? state = null,
        string? settings = null)
    {
        var meta = Meta.Read(source);
        var probe = new Probe(storePath is null ? Path.Combine(Path.GetTempPath(), $"terminusscript-check-{Guid.NewGuid():N}.json") : null);
        var caller = new Caller(meta.Name, meta.Permissions.Keys.ToHashSet(), (grants ?? []).ToHashSet());
        probe.Runtime = new ScriptRuntime(
            source, meta, caller, functions ?? [], reads ?? [], state ?? (() => "{}"),
            new ScriptStore(storePath ?? probe.temporaryStore!, 500_000),
            limits ?? new ScriptLimits(), new ActionBudget(1000),
            line => { lock (probe.Logs) probe.Logs.Add(line); },
            failure => { lock (probe.Failures) probe.Failures.Add(failure); },
            settings ?? Setting.Resolve(meta.Settings, new Dictionary<string, string>()).ToJsonString());
        probe.Runtime.Start();
        return probe;
    }

    public Task Ready() => Task.Delay(200);

    public async Task Until(Func<bool> condition, string what, double seconds = 2)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            lock (Logs) lock (Failures) if (condition()) return;
            await Task.Delay(20);
        }

        throw new TimeoutException($"waited {seconds} s for {what}; logs: {string.Join(" | ", Logs)}; failures: {string.Join(" | ", Failures)}");
    }

    public void Dispose()
    {
        Runtime.Dispose();
        if (temporaryStore is not null) File.Delete(temporaryStore);
    }
}
