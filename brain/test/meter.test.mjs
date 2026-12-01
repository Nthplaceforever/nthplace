// Run with:  npm test   (from the brain folder)
//
// The plan's meter (src/meter.ts): reading the two percents out of the agent
// program's own words, counting every kind of token in conversation files once,
// and saying what the readings show without claiming more than they do.

import { mkdirSync, mkdtempSync, rmSync, writeFileSync, appendFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

process.env.NTHPLACE_HOME = mkdtempSync(join(tmpdir(), "nebula-meter-home-"));
const { countEverything, family, meterText, parseMeter } = await import("../src/meter.ts");

let wrong = 0;
let count = 0;
function check(what, got, expected) {
  count++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}

const words = "## Usage\n\n> Claude max subscription usage\n\n### Limits\n\n**Weekly · all models** — **29%** · Resets Dec 4, 1:00 AM PST\n\n`██████░░░░`\n\n**Weekly · Fable** — **52%** · Resets Dec 4, 1:00 AM PST\n\n---\n### This session\n| Cost | API time |\n";
check("the two limits and the reset, from the meter's words", parseMeter(words), { week: 29, fable: 52, resets: "Dec 4, 1:00 AM PST" });
check("a meter with only the one limit", parseMeter("**Weekly · all models** — **7%** · Resets Dec 4"), { week: 7, fable: null, resets: "Dec 4" });
check("words that are not a meter", parseMeter("Not signed in."), { week: null, fable: null, resets: "" });
check("model families", ["claude-fable-5-2", "claude-sonnet-5-5", "claude-haiku-5-5-20261001", "gpt-x", ""].map(family), ["fable", "sonnet", "haiku", "other", "other"]);

// ---- counting what was used ----
const projects = mkdtempSync(join(tmpdir(), "nebula-meter-"));
mkdirSync(join(projects, "a"));
mkdirSync(join(projects, "b"));
const line = (id, model, input, written, hour, minutes, reread) =>
  JSON.stringify({ type: "assistant", message: { id, model, usage: { input_tokens: input, output_tokens: written, cache_creation_input_tokens: hour + minutes, cache_read_input_tokens: reread, cache_creation: { ephemeral_1h_input_tokens: hour, ephemeral_5m_input_tokens: minutes } } } }) + "\n";
writeFileSync(join(projects, "a", "s1.jsonl"), line("m1", "claude-fable-5-2", 10, 100, 1000, 0, 0) + line("m1", "claude-fable-5-2", 10, 150, 1000, 0, 0) + line("m2", "claude-fable-5-2", 5, 50, 0, 200, 1150) + '{"type":"user","message":{"content":"hi"}}\n' + "not json with \"usage\" in it\n");
writeFileSync(join(projects, "b", "s2.jsonl"), line("n1", "claude-sonnet-5-5", 1, 2, 3, 4, 5) + JSON.stringify({ type: "assistant", message: { id: "n2", model: "<synthetic>", usage: { output_tokens: 99 } } }) + "\n");
writeFileSync(join(projects, "b", "notes.txt"), line("zz", "claude-fable-5-2", 9, 9, 9, 9, 9));
const state = { files: {} };
let totals = countEverything(projects, state);
check("every conversation file, by model family, each reply once at its largest", totals, {
  fable: { written: 200, input: 15, storedHour: 1000, storedMinutes: 200, reread: 1150, replies: 2 },
  sonnet: { written: 2, input: 1, storedHour: 3, storedMinutes: 4, reread: 5, replies: 1 },
});
appendFileSync(join(projects, "a", "s1.jsonl"), line("m3", "claude-fable-5-2", 1, 1, 1, 1, 1));
totals = countEverything(projects, state);
check("a second look adds only what is new", [totals.fable.replies, totals.fable.written, totals.sonnet.replies], [3, 201, 1]);
check("with nothing to read, nothing is counted", countEverything(join(projects, "none"), { files: {} }), {});

// ---- what the readings say ----
const noon = Date.parse("2026-11-30T20:00:00Z");
const t = (written, input, storedHour, storedMinutes, reread, replies) => ({ written, input, storedHour, storedMinutes, reread, replies });
const reading = (hoursAgo, week, fable, fableTotals) => ({ at: new Date(noon - hoursAgo * 3_600_000).toISOString(), week, fable, resets: "Dec 4, 1:00 AM PST", totals: { fable: fableTotals, sonnet: t(1000, 0, 0, 0, 0, 1) } });
check("no reading yet", meterText([], noon).split("\n")[1], "  No reading yet. The brain takes one an hour; it costs no tokens.");
const one = meterText([reading(0.5, 29, 52, t(0, 0, 0, 0, 0, 0))], noon).split("\n");
check("one reading: where the meter stands", one[1], "  This week, all models: 29% used. The top model's own limit: 52% used. Resets Dec 4, 1:00 AM PST. Read 30 min ago.");
check("one reading: no claim about what a percent costs", one[2], "  1 reading so far. What a percent costs can be worked out once the meter has moved between readings.");
const several = meterText(
  [
    reading(60, 90, 95, t(0, 0, 0, 0, 0, 0)), // last week, before the reset: left out
    reading(5, 26, 47, t(1_000_000, 100, 2_000_000, 0, 100_000_000, 10)),
    reading(3, 27, 49, t(1_200_000, 200, 2_500_000, 0, 130_000_000, 20)),
    reading(0, 29, 52, t(1_500_000, 600, 3_400_000, 0, 180_000_000, 40)),
  ],
  noon,
).split("\n");
check("several readings: what went with the points the meter moved, since this week's first", several[2], "  Over the last 5 h the meter moved 3 points (the top model's: 5), while this PC used: written 500k, stored for an hour 1.4M, stored for five minutes 0, not stored 500, reread 80M.");
check("and a caution that it is a rough guide", several[3].includes("other devices"), true);
check("a meter that could not be read is passed over", meterText([reading(2, 29, 52, t(0, 0, 0, 0, 0, 0)), { at: new Date(noon).toISOString(), week: null, fable: null, resets: "", totals: {} }], noon).split("\n")[1].includes("Read 2 h ago"), true);

console.log(`${count - wrong} of ${count} meter checks correct`);
for (const folder of [projects, process.env.NTHPLACE_HOME]) {
  try {
    rmSync(folder, { recursive: true, force: true });
  } catch {}
}
process.exit(wrong ? 1 : 0);
