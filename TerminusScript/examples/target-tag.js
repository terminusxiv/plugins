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
                   description: "Out of reach, or the opener failed" },
    letGo: { label: "Clear my target after the opener", type: "bool", default: true,
             description: "Clearing the target is expected to stop auto-attack" },
  },
});

// Target a mark (mounted is fine) and step away. When someone else pulls it, this script tags it once, so you get
// credit, then clears your target so auto-attack stops. Out of reach, it pings you until the mark comes in reach,
// dies, or you change or clear your target. The opener per job, the ping interval, the two sounds and clearing the
// target are settings in /tscript. A target that was already fighting when you picked it is left to you.

// The openers share the global cooldown ("Not yet ready."), and just after dismounting the game may still say "Cannot
// execute at this time." Wait either out (a GCD is 2.5 s at most) instead of giving up.
async function whenReady(act) {
  for (let tries = 0; ; tries++) {
    try { return await act(); } catch (error) {
      if (!/not yet ready|cannot execute at this time/i.test(error.message) || tries >= 8) throw error;
      await sleep(400);
    }
  }
}

async function tag(e) {
  const opener = settings.opener[state.job];
  if (!opener) return alert(`${e.name} pulled; ${state.job} has no opener here, tag it yourself`, { sound: settings.cannotSound });
  await alert(`${e.name} pulled`, { sound: settings.pulledSound });
  let pinged = Date.now();
  for (;;) {
    if (currentTarget() !== e.id) return log(`${e.name} ${e.id} is no longer my target; stopped`);
    const now = enemies().find(near => near.id === e.id);
    if (!now) return log(`${e.name} ${e.id} is dead or gone; stopped`);
    if (await inReach(opener, e.id)) break;
    if (Date.now() - pinged >= settings.pingEvery * 1000) {
      await alert(`${e.name} is out of reach: ${now.distance}y`, { sound: settings.cannotSound });
      pinged = Date.now();
    }
    await sleep(500);
  }
  if (state.mounted) await dismount();
  await whenReady(() => action(opener, { target: e.id }));
  if (settings.letGo) await clearTarget();
  log(`tagged ${e.name} ${e.id}${settings.letGo ? " and let go of it" : ""}`);
}

let busy = false;
on("enemy_combat", async e => {
  if (!e.started || busy || e.id !== currentTarget()) return;
  busy = true;
  try { await tag(e); } catch (error) {
    await alert(`could not tag ${e.name}: ${error.message}`, { sound: settings.cannotSound });
  } finally { busy = false; }
});
