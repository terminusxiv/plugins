meta({
  name: "mob-watch",
  description: "Log enemies coming and going, and target one as soon as it is fighting",
  permissions: { Combat: "target an enemy that someone is fighting" },
  actsPerMinute: 12,
});

const show = e => `${e.name}${e.rank ? ` [${e.rank}]` : ""} lv${e.level} ${e.id} ${e.distance}y ${e.hp}%${e.inCombat ? " fighting" : ""}`;

log(`enemies now: ${enemies().map(show).join(", ") || "none"}`);

on("enemy_near", e => log(`${e.initial ? "already near" : "near"}: ${show(e)}`));
on("enemy_left", ({ id, name, dead }) => log(`left: ${name} ${id}${dead ? " (dead)" : ""}`));

on("enemy_combat", async ({ id, name, started, hp }) => {
  log(`${started ? "pulled" : "calm again"}: ${name} ${id} at ${hp}%`);
  if (started) await target(id);
});

// Nothing targeted but something nearby is fighting: target it. Covers arriving at a fight already under way.
every(5, async () => {
  if (currentTarget() !== null) return;
  const fighting = enemies().find(e => e.inCombat && e.targetable);
  if (!fighting) return;
  log(`no target; taking ${show(fighting)}`);
  await target(fighting.id);
});
