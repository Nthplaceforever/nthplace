// Run with:  npm test   (from the brain folder)
//
// Choosing models: the level a lead gives a task (src/team.ts `readLevel`), and
// the Fable watch (src/models.ts), which moves leads off the top model when the
// week's limit for it is nearly used and back when it has reset. The parts that
// need no agent.

import { mkdtempSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const home = mkdtempSync(join(tmpdir(), "nebula-models-"));
process.env.NTHPLACE_HOME = home;
const { readLevel } = await import("../src/team.ts");
const { isTopModel, loadModelSettings, whatNow } = await import("../src/models.ts");

let wrong = 0;
let count = 0;
function check(what, got, expected) {
  count++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}

// ---- the level of a task ----
check("no brackets is normal", readLevel(undefined), "normal");
check("empty brackets is normal", readLevel("  "), "normal");
check("the three levels, however they are written", ["easy", " Hard ", "NORMAL"].map(readLevel), ["easy", "hard", "normal"]);
check("anything else is not a level", ["opus", "very hard", "urgent", "1"].map(readLevel), [null, null, null, null]);
// The line a lead writes, as team.ts reads it.
const line = /^@task\s+([^:\s(]+)\s*(?:\(([^)]*)\))?\s*:\s*(.+)$/;
const parts = (text) => { const m = line.exec(text); return m ? [m[1], readLevel(m[2]), m[3]] : null; };
check("a task with no level", parts("@task api: add a login route"), ["api", "normal", "add a login route"]);
check("a hard task", parts("@task api (hard): design the session store"), ["api", "hard", "design the session store"]);
check("an easy task, no space before the bracket", parts("@task api(easy): rename foo to bar"), ["api", "easy", "rename foo to bar"]);
check("brackets later in the task are the task's own", parts("@task api: fix parse(x) (it throws)"), ["api", "normal", "fix parse(x) (it throws)"]);
check("a colon inside the task", parts("@task web (easy): change the title to: Home"), ["web", "easy", "change the title to: Home"]);
check("not a level, still a task", parts("@task api (opus): do it"), ["api", null, "do it"]);

// ---- the Fable watch ----
const now = Date.parse("2026-12-01T12:00:00Z");
const reading = (fable, hoursAgo = 0.5) => ({ at: new Date(now - hoursAgo * 3_600_000).toISOString(), fable });
check("under the limit, well under: move back", whatNow(reading(52), 80, now), "back");
check("at the limit: move off", whatNow(reading(80), 80, now), "off");
check("over it: move off", whatNow(reading(97), 80, now), "off");
check("just under it: stay, so leads do not flap", whatNow(reading(75), 80, now), "stay");
check("ten under it: still stay", whatNow(reading(70), 80, now), "stay");
check("after the reset: move back", whatNow(reading(3), 80, now), "back");
check("no reading", whatNow(undefined, 80, now), "stay");
check("a meter that could not be read", whatNow(reading(null), 80, now), "stay");
check("an old reading says nothing about now", whatNow(reading(95, 5), 80, now), "stay");
check("a reading with no time", whatNow({ at: "", fable: 95 }, 80, now), "stay");
check("the watch switched off", whatNow(reading(95), 0, now), "stay");
check("which choices are the top model", [isTopModel("default", "Account default"), isTopModel("fable", "Fable 5.2"), isTopModel("claude-fable-5-2", ""), isTopModel("opus", "Opus 5.5"), isTopModel("sonnet", "Sonnet 5.5")], [true, true, true, false, false]);

check("settings: the defaults", loadModelSettings(join(home, "none.json")), { fableLimit: 75, fallback: "opus", moved: {} });
writeFileSync(join(home, "m.json"), JSON.stringify({ fableLimit: 65, fallback: "sonnet", moved: { lead: "default", bad: 7 }, extra: true }));
check("settings: as saved, with what is not understood left out", loadModelSettings(join(home, "m.json")), { fableLimit: 65, fallback: "sonnet", moved: { lead: "default" } });
writeFileSync(join(home, "bad.json"), JSON.stringify({ fableLimit: 400, fallback: "" }));
check("settings: nonsense falls back to the defaults", loadModelSettings(join(home, "bad.json")), { fableLimit: 75, fallback: "opus", moved: {} });
writeFileSync(join(home, "broken.json"), "{");
check("settings: an unreadable file", loadModelSettings(join(home, "broken.json")).fableLimit, 75);

console.log(`${count - wrong} of ${count} model checks correct`);
process.exit(wrong ? 1 : 0);
