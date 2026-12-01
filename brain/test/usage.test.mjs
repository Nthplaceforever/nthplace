// Run with:  npm test   (from the brain folder)
//
// Token usage (src/usage.ts): counts come from the agent's own conversation
// file. A reply written as several lines is counted once; only what was added
// to the file is read on a second look; today is told apart from before; a
// half-written line waits; a missing file counts as nothing rather than failing.

import { appendFileSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { agentUsage, conversationFolder, findConversation, historyText, isWarm, short, total, usageHistory, usageText } from "../src/usage.ts";

let wrong = 0;
let count = 0;
function check(what, got, expected) {
  count++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}

const projects = mkdtempSync(join(tmpdir(), "nebula-usage-"));
const folder = join(projects, "C--code-shop");
mkdirSync(folder);
const session = "11111111-2222-3333-4444-555555555555";
const file = join(folder, session + ".jsonl");
const TODAY = "2026-11-30";
// Noon local time on a day, so the local date is that day in any time zone.
const at = (day) => new Date(`${day}T12:00:00`).toISOString();
const reply = (id, day, usage, model = "claude-fable-5-2") => JSON.stringify({ type: "assistant", timestamp: at(day), message: { id, model, role: "assistant", usage } }) + "\n";
const use = (input, written, stored, reread) => ({ input_tokens: input, output_tokens: written, cache_creation_input_tokens: stored, cache_read_input_tokens: reread });

writeFileSync(
  file,
  JSON.stringify({ type: "user", timestamp: at("2026-11-29"), message: { role: "user", content: "hi" } }) + "\n" +
    reply("msg_1", "2026-11-29", use(10, 100, 2000, 0)) +
    // The same reply again, as its next block is written: counted once, at its largest.
    reply("msg_1", "2026-11-29", use(10, 150, 2000, 0)) +
    reply("msg_2", TODAY, use(5, 300, 500, 2100)) +
    "this line is not JSON\n" +
    JSON.stringify({ type: "assistant", timestamp: at(TODAY), message: { id: "msg_x", model: "<synthetic>" } }) + "\n",
);

check("the conversation file is found by its session id", findConversation(session, projects), file);
check("an id that is not an id is not looked for", findConversation("../../etc", projects), null);
check("an unknown session has no file", findConversation("99999999-2222-3333-4444-555555555555", projects), null);

let usage = agentUsage("api", session, TODAY, projects);
check("found", usage.found, true);
check("all time: two replies, the repeated one counted once at its largest", usage.all, { written: 450, fresh: 2515, reread: 2100, replies: 2 });
check("today: only today's reply", usage.today, { written: 300, fresh: 505, reread: 2100, replies: 1 });
check("context is what the last reply had in front of it", usage.context, 2605);
check("the model is the last real one", usage.model, "claude-fable-5-2");
check("total", total(usage.all), 5065);

// More arrives: a whole reply, and the start of another line.
appendFileSync(file, reply("msg_3", TODAY, use(2, 40, 0, 2700)) + '{"type":"assistant","timestamp":"');
usage = agentUsage("api", session, TODAY, projects);
check("a second look adds only what is new", [usage.all.replies, usage.today.written, usage.context], [3, 340, 2702]);
// The half-written line is finished.
appendFileSync(file, at(TODAY) + '","message":{"id":"msg_4","model":"claude-sonnet-5-5","usage":{"input_tokens":1,"output_tokens":9,"cache_read_input_tokens":90}}}\n');
usage = agentUsage("api", session, TODAY, projects);
check("a line that was half written is counted once it is whole", [usage.all.replies, usage.today.written, usage.model], [4, 349, "claude-sonnet-5-5"]);
check("tomorrow, none of it is today's", agentUsage("api", session, "2026-12-01", projects).today, { written: 0, fresh: 0, reread: 0, replies: 0 });

// The file is rewritten shorter (the agent program compacted it): start again.
writeFileSync(file, reply("msg_9", TODAY, use(1, 2, 3, 4)));
usage = agentUsage("api", session, TODAY, projects);
check("a file that shrank is read again from the start", usage.all, { written: 2, fresh: 4, reread: 4, replies: 1 });

check("no session yet", agentUsage("new", undefined, TODAY, projects).found, false);
const gone = agentUsage("gone", "99999999-2222-3333-4444-555555555555", TODAY, projects);
check("a session with no file counts as nothing", [gone.found, gone.context, gone.today, gone.all, gone.coldAll, gone.lastAt], [false, 0, { written: 0, fresh: 0, reread: 0, replies: 0 }, { written: 0, fresh: 0, reread: 0, replies: 0 }, { turns: 0, tokens: 0 }, 0]);

// ---- stored for how long, and cold rebuilds ----
const coldSession = "55555555-2222-3333-4444-555555555555";
const coldFolder = join(projects, "C--code-lead"); // its own folder, so the day counts further down do not see it
mkdirSync(coldFolder);
const stored = (id, day, input, written, hour, minutes, reread) =>
  JSON.stringify({ type: "assistant", timestamp: at(day), message: { id, model: "claude-fable-5-2", usage: { input_tokens: input, output_tokens: written, cache_creation_input_tokens: hour + minutes, cache_read_input_tokens: reread, cache_creation: { ephemeral_1h_input_tokens: hour, ephemeral_5m_input_tokens: minutes } } } }) + "\n";
writeFileSync(
  join(coldFolder, coldSession + ".jsonl"),
  stored("c1", "2026-11-29", 10, 50, 45_000, 0, 0) +          // the first reply stores the start of the conversation: not a rebuild
    stored("c2", "2026-11-29", 5, 50, 2_000, 0, 45_000) +      // warm: reads what was stored
    stored("c3", TODAY, 5, 50, 150_000, 0, 0) +                // cold: nearly all of a long conversation stored again
    stored("c4", TODAY, 5, 50, 1_000, 0, 150_000) +            // warm again
    stored("c5", TODAY, 5, 50, 20_000, 0, 10_000) +            // most of it stored again, but it is small: not counted
    stored("c6", TODAY, 7, 50, 0, 3_000, 151_000),             // a little stored for five minutes
);
const chilled = agentUsage("lead", coldSession, TODAY, projects);
check("a cold rebuild is a reply that stores most of a long conversation again", [chilled.coldToday, chilled.coldAll], [{ turns: 1, tokens: 150_000 }, { turns: 1, tokens: 150_000 }]);
check("today's new tokens by how long they are kept", [chilled.storedHour, chilled.storedMinutes, chilled.unstored], [171_000, 3_000, 22]);
check("how long its stored conversation lasts follows the last thing stored", chilled.keptMinutes, 5);
check("when it last replied", chilled.lastAt, Date.parse(at(TODAY)));
const noon = Date.parse(at(TODAY));
check("warm within the hour, with room for the reply", [isWarm(noon, 60, noon + 50 * 60_000), isWarm(noon, 60, noon + 55 * 60_000), isWarm(noon, 5, noon + 3 * 60_000), isWarm(0, 60, noon)], [true, false, false, false]);

check("short numbers", [0, 950, 1000, 12_400, 418_000, 999_499, 999_600, 1_240_000, 9_960_000, 34_400_000].map(short), ["0", "950", "1k", "12k", "418k", "999k", "1.0M", "1.2M", "10M", "34M"]);

const tokens = (written, fresh, reread, replies) => ({ written, fresh, reread, replies });
const rest = { coldToday: { turns: 0, tokens: 0 }, coldAll: { turns: 0, tokens: 0 }, storedHour: 0, storedMinutes: 0, unstored: 0, lastAt: 0, keptMinutes: 60 };
const text = usageText(
  [
    { ...rest, name: "lead", found: true, model: "claude-fable-5-2", context: 254_000, today: tokens(1000, 100_000, 300_000, 7), all: tokens(2000, 200_000, 600_000, 14), coldToday: { turns: 1, tokens: 160_000 }, coldAll: { turns: 3, tokens: 400_000 }, storedHour: 90_000, storedMinutes: 9_000, unstored: 1_000, lastAt: noon },
    { ...rest, name: "worker", found: true, model: "claude-sonnet-5-5", context: 20_000, today: tokens(5000, 500_000, 1_000_000, 20), all: tokens(5000, 500_000, 1_000_000, 20) },
    { ...rest, name: "solo", found: true, model: "", context: 0, today: tokens(0, 0, 0, 0), all: tokens(10, 20, 30, 1) },
    { ...rest, name: "fresh", found: false, model: "", context: 0, today: tokens(0, 0, 0, 0), all: tokens(0, 0, 0, 0) },
  ],
  [{ lead: "lead", workers: ["worker", "left"] }, { lead: "other", workers: [] }],
  noon + 3 * 3_600_000,
).split("\n");
check("how today's new tokens were kept", text[2], "Of today's new tokens: 90k stored for an hour, 9k stored for five minutes, 1k not stored.");
check("cold rebuilds are counted at the top", text[3].startsWith("Cold rebuilds today: 1 replies stored 160k tokens again."), true);
check("a heavy agent is told what a fresh start would save", text.find((l) => l.includes("every step rereads")), "      every step rereads 254k: a fresh start would bring that to about 45k");
check("and its cold rebuilds", text.find((l) => l.includes("cold rebuilds:")), "      cold rebuilds: 1 today (160k stored again), 3 in all (400k)");
check("and that it has gone cold, so a fresh start is free", text.some((l) => l.includes("its stored conversation has run out: the next prompt stores 254k again")), true);
check("with none, the top says so", usageText([], []).includes("Cold rebuilds today: none."), true);
check("the first line is today's total", text[0], "Today: 1.9M (written 6k, new 600k, reread 1.3M) in 27 replies.");
check("then all time", text[1], "All time, these agents: 2.3M (written 7k, new 700k, reread 1.6M) in 35 replies.");
check("a team is its lead and the workers that are still here", text.find((l) => l.includes("'s team")), "  lead's team: today 1.9M, all time 2.3M, 2 agents");
const order = text.filter((l) => /^  \w+: /.test(l)).map((l) => l.trim().split(":")[0]);
check("agents are listed heaviest today first, then heaviest ever", order, ["worker", "lead", "solo", "fresh"]);
check("an agent's line", text.find((l) => l.startsWith("  worker:")), "  worker: today 1.5M (written 5k, new 500k, reread 1.0M), 20 replies");
check("and its second line", text[text.findIndex((l) => l.startsWith("  worker:")) + 1], "      all time 1.5M in 20 replies; context now 20k; sonnet 5.5");
check("an agent with nothing counted says so", text.find((l) => l.startsWith("  fresh:")).includes("nothing counted yet"), true);
check("no team section without a team", usageText([], []).includes("TEAMS"), false);

// ---- over time ----
check("the folder a folder's conversations are kept in", [conversationFolder("C:\\Users\\me\\nthplace"), conversationFolder("C:\\Users\\me\\.nthplace\\work\\fps")], ["C--Users-me-nthplace", "C--Users-me--nthplace-work-fps"]);
const home = "C:\\code\\shop";               // conversationFolder(home) is the folder made above
const work = "C:\\brain\\work";
const workerFolder = join(projects, conversationFolder(work + "\\hands"));
mkdirSync(workerFolder);
const earlier = "22222222-2222-3333-4444-555555555555", desk = "33333333-2222-3333-4444-555555555555";
writeFileSync(join(workerFolder, earlier + ".jsonl"), reply("m1", "2026-11-28", use(0, 1000, 0, 9000)) + reply("m2", "2026-11-29", use(0, 500, 0, 500)));
writeFileSync(join(folder, desk + ".jsonl"), reply("d1", "2026-11-29", use(100, 200, 300, 400)));
mkdirSync(join(projects, "C--somewhere-else"));
writeFileSync(join(projects, "C--somewhere-else", "44444444-2222-3333-4444-555555555555.jsonl"), reply("x1", TODAY, use(9, 9, 9, 9)));
const ledgerFile = join(projects, "usage.json");
const ask = (extra = {}) => usageHistory({ agents: [{ name: "api", sessionId: session, folders: [home] }], workFolder: work, ownFolders: [], ledgerFile, days: 4, today: TODAY, projects, ...extra });
let history = ask();
check("the last four days, oldest first, every day present", history.days.map((d) => d.day), ["2026-11-27", "2026-11-28", "2026-11-29", TODAY]);
check("a day with nothing", history.days[0], { day: "2026-11-27", written: 0, fresh: 0, reread: 0, replies: 0, who: {} });
check("an earlier worker's conversation is counted, by its copy's name", history.days[1], { day: "2026-11-28", written: 1000, fresh: 0, reread: 9000, replies: 1, who: { "hands (earlier)": 10000 } });
check("a conversation in the project folder that is no agent's is the desk's", history.days[2].who, { "hands (earlier)": 1000, "at the desk": 1000 });
check("today is the running agent's, and another project's folder is left out", history.days[3], { day: TODAY, written: 2, fresh: 4, reread: 4, replies: 1, who: { api: 10 } });
check("today by the hour: all of it at noon", history.hours.map((n, hour) => (n ? hour + ":" + n : "")).filter(Boolean), ["12:10"]);
// The agent program deletes an old conversation: its days stay, from the ledger.
rmSync(join(workerFolder, earlier + ".jsonl"));
history = ask();
check("a deleted conversation's days are kept", history.days[1].who, { "hands (earlier)": 10000 });
const lines = historyText(history).split("\n");
check("the days as text start at the first day with anything", lines[1], "  Sat 11-28    10k  ##############################");
check("each day says who used most", lines[2], "             most: hands (earlier) 10k");
check("today is marked", lines.at(-2).endsWith("(today)"), true);
check("nothing to show", historyText({ today: TODAY, days: [], hours: [] }), "BY DAY\n  Nothing counted yet.");

console.log(`${count - wrong} of ${count} usage checks correct`);
try {
  rmSync(projects, { recursive: true, force: true });
} catch {}
process.exit(wrong ? 1 : 0);
