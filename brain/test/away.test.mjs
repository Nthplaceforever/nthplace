// Run with:  npm test   (from the brain folder)
//
// "While you were out" (src/away.ts): the report must put what needs the user
// first, must not repeat an agent, and must only tell what happened in the time
// the user was gone.

import { Journal, awayText, ago } from "../src/away.ts";

let wrong = 0;
let total = 0;
function check(what, got, expected) {
  total++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}

const MIN = 60_000;
let clock = 1_000_000_000;
const agents = new Map();
const agent = (name, state, output = [], approvals = [], detail = null) => agents.set(name, { name, kind: "claude", cwd: "C:\\code", state, detail, approvals, output: output.map((e, i) => ({ id: i + 1, kind: e[0], text: e[1] })), options: [] });
const journal = new Journal((name) => agents.get(name), () => clock);
const state = (name, value, detail = null) => {
  agents.get(name).state = value;
  agents.get(name).detail = detail;
  journal.note({ type: "state", agent: name, state: value, detail, approvals: agents.get(name).approvals, ts: clock });
};
const rows = (minutes, pack = null) => journal.rows([...agents.values()], pack, minutes * 60);
const brief = (list) => list.map((r) => `${r.section}:${r.agent}`);

// An hour ago: "old" finished a turn. That is before the user left.
agent("old", "idle", [["user", "tidy the readme"], ["agent", "Tidied."]]);
state("old", "working");
state("old", "done");
clock += 60 * MIN;

// The user leaves now. While they are gone:
agent("api", "idle", [["user", "add a login route"], ["agent", "Done. **POST /login** is in routes.ts and its test passes.\nMore detail here."]]);
state("api", "working");
clock += 5 * MIN;
state("api", "done");

agent("web", "idle", [["user", "make the header sticky"]]);
state("web", "working");
agents.get("web").approvals = [{ id: "a1", toolCallId: "t", title: "Write header.css", toolKind: "edit", input: null, options: [] }];
state("web", "needs_approval");

agent("docs", "idle", [["user", "build the site"]]);
state("docs", "working");
clock += 2 * MIN;
state("docs", "error", "stopped: max_tokens");

agent("lead", "idle", [["user", "Goal: ship login"], ["agent", "Splitting it.\n@task w1: add the route"]]);
state("lead", "working");
state("lead", "done");
state("lead", "working");
clock += 3 * MIN;

agent("guide", "idle", [["user", "hello"], ["agent", "Hi."]]);
state("guide", "working");
state("guide", "done");

// Ten minutes away: everything above except "old".
let got = rows(15);
check("order and membership", brief(got), ["needs:web", "failed:docs", "finished:api", "working:lead"]);
check("a finished row leads with the agent's own words", got[2].title, "Done. POST /login is in routes.ts and its test passes. More detail here.");
check("a finished row says what was asked", got[2].detail, "Asked: add a login route");
check("a request shows what is asked for", got[0].title, "Asks to: Write header.css");
check("an error shows why", got[1].title, "stopped: max_tokens");
check("a busy agent that finished turns says so", got[3].detail, "Finished 1 turn while you were out, now on the next.");
check("orders to the brain are not shown as the agent's words", journal.moments.find((m) => m.agent === "lead").text, "Splitting it.");

// Two hours away reaches back to "old" as well.
check("a longer absence reaches further back", brief(rows(120)).includes("finished:old"), true);
// One minute away: nothing finished in that time, but what needs the user still shows.
check("what needs the user shows however short the absence", brief(rows(1)), ["needs:web", "failed:docs", "working:lead"]);

// A package waiting comes first, and a merged one counts as finished.
const pack = { id: "p1", lead: "lead", notes: "Login route and test.", merges: [{ worker: "w1", branch: "agent/w1", commits: [], files: [], diff: "" }], commands: [], state: "waiting", result: "" };
journal.note({ type: "package", package: pack });
journal.note({ type: "package", package: pack }); // told twice, counted once
state("lead", "done");
got = rows(15, pack);
check("a waiting package is first", brief(got)[0], "needs:lead");
check("the lead is listed once", got.filter((r) => r.agent === "lead").length, 1);
journal.note({ type: "package", package: { ...pack, state: "done" } });
got = rows(15, null);
check("a merged package is told", got.some((r) => r.section === "finished" && r.title === "Package merged into the main code"), true);
check("packages are counted once each state", journal.moments.filter((m) => m.kind === "package").length, 1);

// An agent that failed and then finished a later turn is past its failure.
state("docs", "working");
state("docs", "done");
check("a later success clears an earlier failure", brief(rows(15)).includes("failed:docs"), false);

// The text sent to viewers: a summary line, then one line per row, tab separated.
const text = awayText([{ section: "needs", agent: "web", title: "Asks to: Write\ta file", detail: "x\ny", at: 0 }, { section: "finished", agent: "api", title: "Done.", detail: "Asked: it", at: clock - 6 * MIN }], 14 * 60, clock).split("\n");
check("summary line", text[0].split("\t"), ["away", "", "14 min", "1 needs you, 1 finished", ""]);
check("tabs and line breaks inside a field are removed", text[1].split("\t"), ["needs", "web", "Asks to: Write a file", "x y", ""]);
check("how long ago", text[2].split("\t")[4], "6 min");
check("nothing to tell", awayText([], 300, clock).split("\t")[3], "Nothing changed");
check("ago: seconds", ago(20_000), "just now");
check("ago: hours", ago(135 * MIN), "2 h 15 min");

console.log(`${total - wrong} of ${total} away checks correct`);
process.exit(wrong ? 1 : 0);
