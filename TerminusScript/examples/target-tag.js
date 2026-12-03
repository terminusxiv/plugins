meta({
  name: "target-tag",
  description: "Watch the enemy I target: when someone pulls it, get off the mount, tag it once with my ranged opener, and let go of it",
  permissions: {
    Combat: "use one ranged opener on the enemy I target, then clear my target so I stop attacking it",
    Movement: "get off the mount to attack",
  },
  radius: 100,
  actsPerMinute: 12,
  settings: {
    opener: { label: "Opener", type: "action", perJob: true,
              description: "The ranged attack to tag with, per job; a job left on none gets an alert to tag it yourself",
              default: { PLD: 24, WAR: 46, DRK: 3624, GNB: 16143, BST: 44880 } },   // Shield Lob, Tomahawk, Unmend, Lightning Shot, Capture
    pingEvery: { label: "Ping every (s)", type: "number", default: 5, min: 5, max: 60, whole: true,
                 description: "How often to ping while the mark is out of reach" },
    pulledSound: { label: "Sound when it's pulled", type: "sound", default: 6 },
    cannotSound: { label: "Sound when I can't tag it", type: "sound", default: 3,
                   description: "Out of reach, or a step failed" },
    dismount: { label: "Dismount", type: "choice", choices: ["when pulled", "only in reach"], default: "when pulled",
                description: "When pulled: get off the mount right away. Only in reach: stay mounted while the mark is far" },
    stillFor: { label: "Wait before dismounting (s)", type: "number", default: 0, min: 0, max: 10, whole: true,
                description: "Extra seconds standing still before landing me, on top of the 1 s the plugin takes to see I stopped" },
    letGo: { label: "Clear my target after the opener", type: "bool", default: true,
             description: "Clearing the target is expected to stop auto-attack" },
  },
});

// Tag the enemy I target when someone else pulls it, so I get credit while away.
//
// Use: target a mark, mounted or not, and step away. Once someone pulls it, every half second, until it is tagged,
// dies, calms down, or my target changes:
//   1. I am moving: wait, I am steering;
//   2. I am mounted and have stood still for "Wait before dismounting": dismount (landing first when flying); with
//      "Dismount: only in reach", only once it is in reach, pinging meanwhile;
//   3. it is in reach: use the job's opener once, then clear my target so auto-attack stops; done;
//   4. it is out of reach: ping, at most once per "Ping every".
// A step that fails is logged and tried again two seconds later. A mark that calms down ends the watch; a new pull
// starts another. A target already fighting when I pick it is left to
// me; but when the script itself (re)starts while my target fights, after a setting changed for instance, it carries on
// watching.
//
// Not verified: that clearing the target stops auto-attack; the reach check from high in the air.

const ROUND = 500;          // ms between rounds
const AFTER_FAILURE = 2000; // ms before trying a failed step again

// The openers share the global cooldown ("Not yet ready."), and just after dismounting the game may still say "Cannot
// execute at this time." Wait either out (a GCD is 2.5 s at most) instead of counting it as a failure.
async function whenReady(act) {
  for (let tries = 0; ; tries++) {
    try { return await act(); } catch (error) {
      if (!/not yet ready|cannot execute at this time/i.test(error.message) || tries >= 8) throw error;
      await sleep(400);
    }
  }
}

// Why the watch on e is over, or null while it goes on.
function over(e) {
  if (currentTarget() !== e.id) return "is no longer my target";
  const now = enemies().find(near => near.id === e.id);
  if (!now) return "is dead or gone";
  if (!now.inCombat) return "calmed down";
  return null;
}

// One round of the steps above; true once e is tagged. `still` keeps when I last stood still, across rounds.
async function round(e, opener, ping, still) {
  if (state.moving) { still.since = null; return false; }
  still.since ??= Date.now();
  if (state.mounted) {
    if (Date.now() - still.since < settings.stillFor * 1000) return false;
    if (settings.dismount === "only in reach" && !(await inReach(opener, e.id))) { await ping(); return false; }
    await dismount();
    return false;
  }
  if (!(await inReach(opener, e.id))) { await ping(); return false; }
  await whenReady(() => action(opener, { target: e.id }));
  if (settings.letGo) await clearTarget();
  log(`tagged ${e.name} ${e.id}${settings.letGo ? " and let go of it" : ""}`);
  return true;
}

async function watch(e, what) {
  const opener = settings.opener[state.job];
  if (!opener) return alert(`${e.name} ${what}; ${state.job} has no opener set, tag it yourself`, { sound: settings.cannotSound });
  await alert(`${e.name} ${what}`, { sound: settings.pulledSound });
  let pinged = Date.now();
  const ping = async () => {
    if (Date.now() - pinged < settings.pingEvery * 1000) return;
    const now = enemies().find(near => near.id === e.id);
    await alert(`${e.name} is out of reach${now ? `: ${now.distance}y` : ""}`, { sound: settings.cannotSound });
    pinged = Date.now();
  };
  const still = { since: null };
  for (;;) {
    const reason = over(e);
    if (reason) return log(`${e.name} ${e.id} ${reason}; stopped watching`);
    try {
      if (await round(e, opener, ping, still)) return;
      await sleep(ROUND);
    } catch (error) {
      log(`${e.name} ${e.id}: ${error.message}; trying again`);
      await alert(`can't tag ${e.name} yet: ${error.message}`, { sound: settings.cannotSound });
      await sleep(AFTER_FAILURE);
    }
  }
}

// One watch at a time, run as a task: a watch may last longer than an event handler is allowed to.
let watching = null;
function start(e, what) {
  if (watching) return;
  watching = e.id;
  task(async () => { try { await watch(e, what); } finally { watching = null; } });
}

on("enemy_combat", e => { if (e.started && e.id === currentTarget()) start(e, "pulled"); });
on("enemy_near", e => { if (e.initial && e.inCombat && e.id === currentTarget()) start(e, "is fighting; watching it again"); });
