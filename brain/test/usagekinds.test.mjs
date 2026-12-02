// Run with:  npm test   (from the brain folder)
//
// Token usage for the other agent programs (src/usage.ts): Antigravity's
// transcript gives tokens per model step; Kiro's messages.jsonl gives credits
// per prompt turn and no tokens, which the report must say rather than show 0.
// The lines below are shaped like ones the programs wrote on 2026-12-01.

import { appendFileSync, mkdirSync, mkdtempSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { agentUsage, credits, findAgyTranscript, findKiroMessages, usageHistory, usageText } from "../src/usage.ts";

let wrong = 0;
let count = 0;
function check(what, got, expected) {
  count++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}

const TODAY = "2026-12-01";
const at = (day, hour = 12) => new Date(`${day}T${String(hour).padStart(2, "0")}:00:00`).toISOString();

// ---- Antigravity ----
const agyRoot = mkdtempSync(join(tmpdir(), "nthplace-agy-"));
const agySession = "bce72a14-037e-44af-aff7-e211ddd986bd";
const logs = join(agyRoot, agySession, ".system_generated", "logs");
mkdirSync(logs, { recursive: true });
const transcript = join(logs, "transcript.jsonl");
const step = (index, day, input, reread, written, model = "gemini-4-neon-high") =>
  JSON.stringify({ step_index: index, source: "MODEL", type: "PLANNER_RESPONSE", status: "DONE", created_at: at(day), model, input_tokens: input, cache_read_tokens: reread, output_tokens: written, content: "ok" }) + "\n";
writeFileSync(
  transcript,
  JSON.stringify({ step_index: 0, source: "USER_EXPLICIT", type: "USER_INPUT", status: "DONE", created_at: at("2026-11-30"), content: "hi" }) + "\n" +
    step(1, "2026-11-30", 9434, 0, 258) +
    JSON.stringify({ step_index: 2, source: "MODEL", type: "GENERIC", status: "DONE", created_at: at("2026-11-30"), content: "Created file." }) + "\n" +
    step(3, TODAY, 2398, 7377, 61),
);

check("the transcript is found by session id", findAgyTranscript(agySession, agyRoot), transcript);
check("an id that is not an id is not looked for", findAgyTranscript("../x", agyRoot), null);

let gem = agentUsage("gem", agySession, TODAY, agyRoot, "gemini");
check("gemini: found, and it reports tokens", [gem.found, gem.tokens, gem.kind], [true, true, "gemini"]);
check("gemini: all time, the two model steps", gem.all, { written: 319, fresh: 11832, reread: 7377, replies: 2 });
check("gemini: today, only today's step", gem.today, { written: 61, fresh: 2398, reread: 7377, replies: 1 });
check("gemini: context is what the last step read", gem.context, 9775);
check("gemini: model", gem.model, "gemini-4-neon-high");
check("gemini: nothing stored, so no cold rebuilds", [gem.coldAll.turns, gem.storedHour, gem.unstored], [0, 0, 2398]);

appendFileSync(transcript, step(4, TODAY, 100, 9800, 20));
gem = agentUsage("gem", agySession, TODAY, agyRoot, "gemini");
check("gemini: a second look adds the new step", [gem.today.replies, gem.today.written, gem.context], [2, 81, 9900]);

// ---- Kiro ----
const kiroRoot = mkdtempSync(join(tmpdir(), "nthplace-kiro-"));
const kiroSession = "sess_64140476-6d42-4590-80b1-fa6cee097ca3";
mkdirSync(join(kiroRoot, "154375cba44da966", kiroSession), { recursive: true });
const messages = join(kiroRoot, "154375cba44da966", kiroSession, "messages.jsonl");
const line = (id, day, payload) => JSON.stringify({ id, timestamp: at(day), payload }) + "\n";
writeFileSync(
  messages,
  line("u1", "2026-11-30", { type: "user", content: "hi" }) +
    line("m1", "2026-11-30", { type: "session_metadata", key: "creditSplit", value: { main: 0.02, delegated: 0, auxiliary: 0.005 } }) +
    line("t1-usage", "2026-11-30", { type: "usage_summary", promptTurnSummaries: [{ unit: "credit", unitPlural: "credits", usage: 0.04276 }], requestIds: ["a", "b"] }) +
    line("c1", TODAY, { type: "session_metadata", key: "contextUsage", value: { usagePercentage: 0.5583 } }) +
    line("t2-usage", TODAY, { type: "usage_summary", promptTurnSummaries: [{ unit: "credit", unitPlural: "credits", usage: 0.01747 }], requestIds: ["c"] }),
);

check("kiro: messages found under its folder", findKiroMessages(kiroSession, kiroRoot), messages);
const kiro = agentUsage("ergo", kiroSession, TODAY, kiroRoot, "kiro");
check("kiro: found, and it does not report tokens", [kiro.found, kiro.tokens], [true, false]);
check("kiro: credits today and in all", [kiro.credits.today.toFixed(5), kiro.credits.all.toFixed(5)], ["0.01747", "0.06023"]);
check("kiro: replies are calls to the model", [kiro.today.replies, kiro.all.replies], [1, 3]);
check("kiro: no tokens counted", [kiro.all.written, kiro.all.fresh, kiro.all.reread], [0, 0, 0]);
check("kiro: context as a percent", kiro.contextPercent, 0.5583);
check("credits read well", [credits(0.01747), credits(2.5), credits(345.6)], ["0.017", "2.50", "346"]);

// ---- The report ----
const claude = {
  name: "api", kind: "claude", found: true, tokens: true, credits: { today: 0, all: 0 }, contextPercent: -1, model: "claude-opus-5-5", context: 5000,
  today: { written: 100, fresh: 1000, reread: 4000, replies: 3 }, all: { written: 100, fresh: 1000, reread: 4000, replies: 3 },
  coldToday: { turns: 0, tokens: 0 }, coldAll: { turns: 0, tokens: 0 }, storedHour: 0, storedMinutes: 0, unstored: 0, lastAt: 0, keptMinutes: 60,
};
const text = usageText([claude, gem, kiro], []);
check("the totals leave Kiro out and say so", text.includes("Not in these totals: ergo (Kiro)"), true);
check("today's total is Claude's and Gemini's", text.split("\n")[0], "Today: 25k (written 181, new 3k, reread 21k) in 5 replies.");
check("a side by side section", text.includes("BY PROGRAM (side by side)"), true);
check("one line per program", ["  Claude Code, 1 agent:", "  Gemini, 1 agent:", "  Kiro, 1 agent: tokens not reported; today 0.017 credits in 1 replies"].map((s) => text.includes(s)), [true, true, true]);
check("Kiro's agent says not reported, with its context", [text.includes("  ergo (Kiro): tokens not reported"), text.includes("context 0.6% full")], [true, true]);
check("Gemini's agent is named with its program", text.includes("  gem (Gemini): today"), true);
check("Kiro's tokens are never shown as 0", /ergo \(Kiro\): today 0 /.test(text), false);
check("Claude alone has no side by side section", usageText([claude], []).includes("BY PROGRAM"), false);

// ---- Over time: a Gemini agent's steps are in the days ----
const history = usageHistory({
  agents: [{ name: "gem", sessionId: agySession, folders: [], kind: "gemini" }, { name: "ergo", sessionId: kiroSession, folders: [], kind: "kiro" }],
  workFolder: join(agyRoot, "work"), ownFolders: [], ledgerFile: null, days: 2, today: TODAY,
  projects: mkdtempSync(join(tmpdir(), "nthplace-noclaude-")), agyRoot,
});
const day = (d) => history.days.find((x) => x.day === d);
check("history: yesterday's Gemini step", [day("2026-11-30").replies, day("2026-11-30").who.gem], [1, 9692]);
check("history: today's two Gemini steps", [day(TODAY).replies, day(TODAY).who.gem], [2, 19756]);

console.log(`${count - wrong} of ${count} other-program usage checks correct`);
if (wrong) process.exit(1);
