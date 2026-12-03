meta({
  name: "target-tag",
  description: "Watch the enemy I target: when someone pulls it, get off the mount, tag it once with my ranged opener, and let go of it",
  permissions: {
    Combat: "use one ranged opener on the enemy I target, then clear my target so I stop attacking it",
    Movement: "get off the mount to attack",
  },
  radius: 100,
  actsPerMinute: 12,
});

// Target a mark (mounted is fine) and step away. When someone else pulls it, this script tags it once, so you get
// credit, then clears your target so auto-attack stops. Out of reach, it pings you until the mark comes in reach,
// dies, or you change or clear your target. A target that was already fighting when you picked it is left to you.

const OPENER = { PLD: "Shield Lob", WAR: "Tomahawk", DRK: "Unmend", GNB: "Lightning Shot", BST: "Capture" };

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
  const opener = OPENER[state.job];
  if (!opener) return alert(`${e.name} pulled; ${state.job} has no opener here, tag it yourself`, { sound: 6 });
  await alert(`${e.name} pulled`, { sound: 6 });
  for (;;) {                                         // alert() itself holds pings to one every 5 s
    if (currentTarget() !== e.id) return log(`${e.name} ${e.id} is no longer my target; stopped`);
    const now = enemies().find(near => near.id === e.id);
    if (!now) return log(`${e.name} ${e.id} is dead or gone; stopped`);
    if (await inReach(opener, e.id)) break;
    await alert(`${e.name} is out of reach of ${opener}: ${now.distance}y`, { sound: 6 });
    await sleep(500);
  }
  if (state.mounted) await dismount();
  await whenReady(() => action(opener, { target: e.id }));
  await clearTarget();
  log(`tagged ${e.name} ${e.id} with ${opener} and let go of it`);
}

let busy = false;
on("enemy_combat", async e => {
  if (!e.started || busy || e.id !== currentTarget()) return;
  busy = true;
  try { await tag(e); } catch (error) {
    await alert(`could not tag ${e.name}: ${error.message}`, { sound: 6 });
  } finally { busy = false; }
});
