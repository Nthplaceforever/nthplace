// Run with:  npm test   (from the brain folder)
//
// Several teams at once. First the bookkeeping on its own (src/teams.ts): who
// owns whom, name clashes, which lead a request or a package belongs to, and
// reading team.json. Then src/team.ts driving two leads with stand-in agents:
// no real agent, no tokens and no brain, only git in a temporary folder.

import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { MAX_WORKERS, addLead, addWorker, checkTask, chooseAdopted, decisionsFor, isLead, leadOf, packageLead, prune, readTeams, removeLead, removeWorker, routeDecision, teamEndedNotice, teamFields, teamList, workersOf } from "../src/teams.ts";

let wrong = 0;
let total = 0;
function check(what, got, expected) {
  total++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}

// ---------------------------------------------------------------- bookkeeping --

const two = () => {
  const teams = new Map();
  addLead(teams, "api");
  addLead(teams, "web");
  for (const w of ["a1", "a2"]) addWorker(teams, "api", w);
  for (const w of ["w1", "w2"]) addWorker(teams, "web", w);
  return teams;
};
let teams = two();
check("two leads, two workers each", teamList(teams), [{ lead: "api", workers: ["a1", "a2"] }, { lead: "web", workers: ["w1", "w2"] }]);
check("a lead is a lead", isLead(teams, "web"), true);
check("a worker is not a lead", isLead(teams, "w1"), false);
check("owner of a worker", leadOf(teams, "w2"), "web");
check("a lead has no owner", leadOf(teams, "api"), null);
check("an ordinary agent has no owner", leadOf(teams, "solo"), null);
check("workers of someone who is no lead", workersOf(teams, "solo"), []);
workersOf(teams, "api").push("x");
check("the list handed out is a copy", workersOf(teams, "api"), ["a1", "a2"]);

check("a new name is a new worker", checkTask(teams, "api", "a3", false), { ok: true, isNew: true });
check("your own worker is a follow-up", checkTask(teams, "api", "a1", true), { ok: true, isNew: false });
check("another lead's worker is refused", checkTask(teams, "api", "w1", true), { ok: false, problem: '"w1" is already a worker of the lead "web"; pick another name.' });
check("another lead's worker is refused even when it is not running", checkTask(teams, "api", "w1", false).ok, false);
check("another lead's name is refused", checkTask(teams, "api", "web", true), { ok: false, problem: '"web" is the name of another lead; pick another name.' });
check("your own name is refused", checkTask(teams, "api", "api", true).ok, false);
check("an ordinary agent is refused", checkTask(teams, "api", "solo", true), { ok: false, problem: '"solo" is an existing agent that is not one of your workers; pick another name.' });
check("a bad name is refused", checkTask(teams, "api", "../x", false).ok, false);
check("a name too long is refused", checkTask(teams, "api", "n".repeat(33), false).ok, false);
check("someone who is no lead cannot hand out tasks", checkTask(teams, "solo", "s1", false).ok, false);
check("addWorker will not take another's worker", addWorker(teams, "api", "w1"), false);
check("addWorker will not take a lead", addWorker(teams, "api", "web"), false);
check("addWorker twice does not list it twice", [addWorker(teams, "api", "a1"), workersOf(teams, "api")], [true, ["a1", "a2"]]);

for (let i = 3; i <= MAX_WORKERS; i++) addWorker(teams, "api", "a" + i);
check("a full team takes no new worker", checkTask(teams, "api", "extra", false), { ok: false, problem: `You already have ${MAX_WORKERS} workers; reuse one.` });
check("a full team still reuses its own", checkTask(teams, "api", "a4", true), { ok: true, isNew: false });
check("the limit is per team", checkTask(teams, "web", "w3", false), { ok: true, isNew: true });

teams = two();
const waiting = new Map([["r1", { id: "r1", worker: "a1" }], ["r2", { id: "r2", worker: "w1" }], ["r3", { id: "r3", worker: "a2" }]]);
check("a lead decides its own worker's request", routeDecision(teams, "api", "r1", waiting), { ok: true, decision: { id: "r1", worker: "a1" } });
check("a decision for another team's worker is refused", routeDecision(teams, "api", "r2", waiting), { ok: false, problem: "Request r2 is not from one of your workers, so you cannot decide it." });
check("an id nobody has", routeDecision(teams, "api", "r9", waiting), { ok: false, problem: "There is no request r9 waiting." });
check("each lead is shown only its own", decisionsFor(teams, "api", waiting).map((d) => d.id), ["r1", "r3"]);
check("and the other its own", decisionsFor(teams, "web", waiting).map((d) => d.id), ["r2"]);
const packs = new Map([["api", { id: "p4" }], ["web", { id: "p5" }]]);
check("a package id finds its lead", packageLead(packs, "p5"), "web");
check("an unknown package id finds none", packageLead(packs, "p9"), null);

check("removing one lead hands back its workers", removeLead(teams, "api"), ["a1", "a2"]);
check("and leaves the other team alone", teamList(teams), [{ lead: "web", workers: ["w1", "w2"] }]);
check("its former workers are ordinary agents", [leadOf(teams, "a1"), checkTask(teams, "web", "a1", true).ok], [null, false]);
check("its former lead can decide nothing", routeDecision(teams, "api", "r1", waiting).ok, false);
check("removing someone who is no lead does nothing", [removeLead(teams, "solo"), teams.size], [null, 1]);

teams = two();
check("a worker made a lead leaves its team", [addLead(teams, "a1"), workersOf(teams, "api"), workersOf(teams, "a1")], ["api", ["a2"], []]);
check("making a lead a lead again keeps its team", [addLead(teams, "web"), workersOf(teams, "web")], [null, ["w1", "w2"]]);
check("removing a worker", [removeWorker(teams, "w1"), workersOf(teams, "web")], [true, ["w2"]]);
check("removing a worker twice", removeWorker(teams, "w1"), false);

const saved = { lead: "api", teams: [{ lead: "api", workers: ["a1", "a2"] }, { lead: "web", workers: ["w1", "w2"] }], workerModel: "sonnet" };
teams = readTeams(JSON.parse(JSON.stringify(saved)));
check("a saved file loads as it was", teamList(teams), saved.teams);
let gone = prune(teams, (n) => n !== "a2");
check("restoring with a missing worker drops it", [gone, workersOf(teams, "api")], [{ leads: [], workers: ["a2"] }, ["a1"]]);
teams = readTeams(saved);
gone = prune(teams, (n) => n !== "web" && n !== "w2");
check("restoring with a missing lead drops its team only", teamList(teams), [{ lead: "api", workers: ["a1", "a2"] }]);
check("and says who stays behind", gone, { leads: [{ lead: "web", workers: ["w1"] }], workers: ["w2"] });
check("the old one-lead file loads", teamList(readTeams({ lead: "boss", workerModel: "opus" })), [{ lead: "boss", workers: [] }]);
check("the old file with no lead", teamList(readTeams({ lead: null })), []);
check("a file with only worker settings", teamList(readTeams({ workerEffort: "low" })), []);
check("nothing saved", [teamList(readTeams(null)), teamList(readTeams("x")), teamList(readTeams([]))], [[], [], []]);
check("a lead set by an older brain is added", teamList(readTeams({ lead: "late", teams: [{ lead: "api", workers: [] }] })).map((t) => t.lead), ["api", "late"]);
check("an older brain's lead that is already a worker stays one", teamList(readTeams({ lead: "a1", teams: [{ lead: "api", workers: ["a1"] }] })), [{ lead: "api", workers: ["a1"] }]);
check("a worker listed twice belongs to the first", teamList(readTeams({ teams: [{ lead: "api", workers: ["x", "x"] }, { lead: "web", workers: ["x", "api", "y"] }] })), [{ lead: "api", workers: ["x"] }, { lead: "web", workers: ["y"] }]);
check("rubbish entries are skipped", teamList(readTeams({ teams: [null, 5, { lead: "../x" }, { lead: "ok", workers: [7, "a b", "fine"] }, { lead: "bare" }] })), [{ lead: "ok", workers: ["fine"] }, { lead: "bare", workers: [] }]);
check("no more than the limit is restored", workersOf(readTeams({ teams: [{ lead: "l", workers: Array.from({ length: 12 }, (_, i) => "n" + i) }] }), "l").length, MAX_WORKERS);

teams = two();
const all = teamList(teams);
check("the message shows the first team by default", teamFields(teams), { lead: "api", workers: ["a1", "a2"], teams: all });
check("an event shows the team it concerns", teamFields(teams, "web"), { lead: "web", workers: ["w1", "w2"], teams: all });
check("an unknown lead falls back to the first", teamFields(teams, "nobody").lead, "api");
check("no teams", teamFields(new Map()), { lead: "", workers: [], teams: [] });
check("notice with workers", teamEndedNotice("api", ["a1", "a2"], false), "api is no longer a lead. Its workers a1, a2 stay as ordinary agents in their own copies.");
check("notice with one worker", teamEndedNotice("api", ["a1"], true), "The lead api was removed. Its worker a1 stays as an ordinary agent in its own copy.");
check("notice with none", teamEndedNotice("api", [], false), "api is no longer a lead. It had no workers.");

// The one-time move from the old file.
const old = { lead: "boss" };
const REPO = "C:/code/shop";
const at = (name, home = "C:\\code\\Shop") => ({ name, home });
const choose = (file, list, repo = REPO) => chooseAdopted(file, readTeams(file), list, repo);
const running = [at("boss", null), at("one"), at("two"), at("three")];
check("an old file with three matching copies", choose(old, running), { lead: "boss", adopted: ["one", "two", "three"], left: [] });
check("an agent in another repository is not adopted", choose(old, [...running, at("far", "C:\\code\\other"), at("near", "C:\\code\\shop-2")]).adopted, ["one", "two", "three"]);
check("an agent with no copy is not adopted", choose(old, [...running, at("loose", null)]).adopted, ["one", "two", "three"]);
check("neither the lead nor the guide", choose(old, [at("boss"), at("guide"), at("one")]).adopted, ["one"]);
const others = readTeams(old);
addLead(others, "second");
check("not another lead", chooseAdopted(old, others, [at("boss", null), at("second"), at("one")], REPO).adopted, ["one"]);
const many = [at("boss", null), ...Array.from({ length: MAX_WORKERS + 2 }, (_, i) => at("n" + i))];
check("more than the maximum: the oldest are kept", choose(old, many), { lead: "boss", adopted: ["n0", "n1", "n2", "n3", "n4", "n5"], left: ["n6", "n7"] });
check("a lead with no matching agents", choose(old, [at("boss", null)]), { lead: "boss", adopted: [], left: [] });
check("a file with an empty list of teams is left alone", choose({ lead: "boss", teams: [] }, running), null);
check("a file already in the new form is left alone", choose({ lead: "boss", teams: [{ lead: "boss", workers: [] }] }, running), null);
check("a lead that is not running adopts nobody", choose(old, running.slice(1)), null);
check("no lead, nothing to move", [choose({ lead: null }, running), choose({}, running), choose(null, running)], [null, null, null]);
check("an unknown repository moves nothing yet", choose(old, running, null), null);

// --------------------------------------------- team.ts, with stand-in agents --

const root = mkdtempSync(join(tmpdir(), "nebula-team-test-"));
const home = join(root, "home");
const repo = join(root, "project");
mkdirSync(home);
mkdirSync(repo);
process.env.NTHPLACE_HOME = home; // before team.ts (and store.ts behind it) is loaded
const git = (folder, ...args) => execFileSync("git", ["-C", folder, ...args], { encoding: "utf8", windowsHide: true, stdio: ["ignore", "pipe", "pipe"] }).trim();
git(repo, "init", "-q");
for (const [key, value] of [["user.name", "test"], ["user.email", "test@nthplace.local"], ["commit.gpgsign", "false"], ["core.autocrlf", "false"], ["core.hooksPath", join(root, "no-hooks")]]) git(repo, "config", key, value);
writeFileSync(join(repo, "shared.txt"), "start\n");
git(repo, "add", "-A");
git(repo, "commit", "-q", "-m", "start");
// The gatekeeper is off here: it calls a model, and these checks are about which lead a request reaches.
writeFileSync(join(home, "team.json"), JSON.stringify({ lead: "gone", workerModel: "haiku", gatekeeper: false }));

const { answerPackage, askLead, isLead: leads, setLead, startTeam, teamMessages, unsetLead, waitingPackages } = await import("../src/team.ts");

const sleep = (ms = 40) => new Promise((resolve) => setTimeout(resolve, ms));
const agents = new Map();
const taps = [];
const sent = [];
const send = (msg) => { sent.push(msg); for (const tap of taps) tap(msg); };
const snapshot = () => send({ type: "snapshot", protocol: 1, agents: [] });
const spawned = [];
function agent(name, cwd, workspace = null) {
  const a = {
    name, cwd, workspace, state: "idle", heard: [],
    prompt(text) {
      if (a.state === "working") throw new Error("busy");
      a.heard.push(text);
      a.set("working");
    },
    set(state) { a.state = state; send({ type: "state", agent: name, state, detail: null, approvals: [], ts: 0 }); },
    // Ends its turn (starting one first if need be), having said `text`.
    notes: [],
    note(text) { a.notes.push(text); },
    async end(text = "ok") {
      if (a.state !== "working") a.set("working");
      send({ type: "output", agent: name, entryId: 1, kind: "agent", text });
      a.set("done");
      await sleep();
    },
  };
  agents.set(name, a);
  return a;
}
function spawnWorker(name, folder, chosen) {
  const copy = join(home, "work", name);
  if (!existsSync(join(copy, ".git"))) git(folder, "worktree", "add", "-q", "-B", `agent/${name}`, copy, "HEAD");
  const a = agent(name, copy, { folder: copy, home: repo, branch: `agent/${name}` });
  spawned.push([name, chosen.model]);
  snapshot();
  return a;
}
const lastTeam = () => sent.findLast((m) => m.type === "team");
const lastPackage = (lead) => sent.findLast((m) => m.type === "package" && m.package.lead === lead)?.package;
const heard = (name) => agents.get(name).heard.join("\n\n");
const fileTeams = () => JSON.parse(readFileSync(join(home, "team.json"), "utf8"));

const api = agent("api", repo);
const web = agent("web", repo);
agent("solo", repo);
startTeam({ agents, send, spawnWorker }, taps);
check("a saved lead with no agent is dropped on start", fileTeams(), { lead: null, workerModel: "haiku", gatekeeper: false, teams: [] });

setLead("api");
setLead("web", true);
await sleep();
check("two leads at once", [leads("api"), leads("web")], [true, true]);
check("only the briefed one was told", [api.heard.length, /You are the lead/.test(heard("web"))], [0, true]);
await web.end("ready");

await api.end("@task a1: write a1\n@task a2: write a2");
await web.end("@task w1: write w1\n@task w2: write w2\n@task a1: take it\n@task api: you too\n@task solo: and you");
check("each lead made its own workers", lastTeam().teams, [{ lead: "api", workers: ["a1", "a2"] }, { lead: "web", workers: ["w1", "w2"] }]);
check("a task event shows its team", [lastTeam().event, lastTeam().lead, lastTeam().workers], ["task", "web", ["w1", "w2"]]);
check("workers start on the saved model", spawned, [["a1", "haiku"], ["a2", "haiku"], ["w1", "haiku"], ["w2", "haiku"]]);
check("the clashes were sent back to the lead that asked", ['"a1" is already a worker of the lead "api"', '"api" is the name of another lead', '"solo" is an existing agent'].map((t) => heard("web").includes(t)), [true, true, true]);
check("and not to the other", heard("api").includes("pick another name"), false);
check("the teams are saved", fileTeams().teams, lastTeam().teams);
await web.end();

const w = (name) => agents.get(name);
const asked = askLead(w("a1"), "Run the tests", "execute", { command: "npm test" });
let answer = null;
asked.then((v) => (answer = v));
await sleep();
check("only the owning lead is asked", [heard("api").includes("[decide r1] a1 asks"), heard("web").includes("[decide r1]")], [true, false]);
await web.end("@allow r1");
check("another lead cannot decide it", [answer, heard("web").includes("Request r1 is not from one of your workers")], [null, true]);
await web.end();
await api.end("@allow r1");
check("its own lead can", answer, { verdict: "allow" });
check("the cleared event names that team", [lastTeam().event, lastTeam().lead, lastTeam().agent], ["cleared", "api", "a1"]);
const second = askLead(w("w1"), "Run the tests", "execute", { command: "npm test" });
check("an ordinary agent has no lead to ask", askLead(w("solo"), "x", "execute", { command: "npm test" }), null);
check("a lead is nobody's worker", askLead(api, "x", "execute", { command: "npm test" }), null);
await sleep();
await web.end("@deny r2 not needed");
check("ids are unique across teams", await second, { verdict: "deny", reason: "not needed" });
await web.end();

for (const name of ["a1", "a2", "w1", "w2"]) {
  writeFileSync(join(w(name).cwd, `${name}.txt`), name + "\n");
  await w(name).end(`made ${name}.txt`);
  for (const lead of [api, web]) if (lead.state === "working") await lead.end();
}
check("reports reach the right lead", [heard("api").includes("[report] a1 finished"), heard("api").includes("[report] w1"), heard("web").includes("[report] w2 finished"), heard("web").includes("[report] a2")], [true, false, true, false]);

await api.end("@package\napi work\n@end");
await web.end("@package\nweb work\n@end");
const [pa, pw] = [lastPackage("api"), lastPackage("web")];
check("two packages wait at once", waitingPackages().map((p) => p.lead), ["api", "web"]);
check("each holds only its own workers", [pa.merges.map((m) => m.worker), pw.merges.map((m) => m.worker)], [["a1", "a2"], ["w1", "w2"]]);
check("a new viewer gets the teams and both packages", teamMessages().map((m) => m.type), ["team", "package", "package"]);

await api.end("@package\napi work, again\n@end");
const pa2 = lastPackage("api");
check("a newer package replaces that lead's only", waitingPackages().map((p) => p.id).sort(), [pw.id, pa2.id].sort());
check("viewers are told the old one is gone", sent.some((m) => m.type === "package" && m.package.id === pa.id && m.package.state === "rejected"), true);
check("the replaced one cannot be approved", answerPackage(pa.id, true), "that package is no longer waiting");
check("approving one by id", answerPackage(pw.id, true), null);
check("the other still waits", waitingPackages().map((p) => p.id), [pa2.id]);
check("the second merges on top", answerPackage(pa2.id, true), null);
check("the main code has everyone's work", ["a1", "a2", "w1", "w2"].map((n) => existsSync(join(repo, `${n}.txt`))), [true, true, true, true]);
check("both ended well", [lastPackage("web").state, lastPackage("api").state], ["done", "done"]);
await sleep(1200);
for (const lead of [api, web]) if (lead.state === "working") await lead.end();
await sleep(1200);
check("each lead heard its own result", [heard("api").includes("[package] The user approved"), heard("web").includes("[package] The user approved")], [true, true]);
for (const lead of [api, web]) if (lead.state === "working") await lead.end();

// The same line changed by both teams: the second package stops.
for (const [lead, worker] of [[api, "a1"], [web, "w1"]]) {
  await lead.end(`@task ${worker}: change shared`);
  writeFileSync(join(w(worker).cwd, "shared.txt"), worker + "\n");
  await w(worker).end();
  if (lead.state === "working") await lead.end();
  await lead.end("@package\nshared\n@end");
}
answerPackage(lastPackage("api").id, true);
answerPackage(lastPackage("web").id, true);
check("a conflict stops the second as before", [lastPackage("api").state, lastPackage("web").state, /does not merge cleanly/.test(lastPackage("web").result)], ["done", "failed", true]);
check("and leaves nothing half merged", [readFileSync(join(repo, "shared.txt"), "utf8"), git(repo, "status", "--porcelain", "--untracked-files=no")], ["a1\n", ""]);
for (const lead of [api, web]) if (lead.state === "working") await lead.end();

// A running command holds back another package for the same project.
await api.end('@package\nslow\n@run node -e "setTimeout(()=>{},600)"\n@end');
await web.end('@package\nnext\n@run node -e "0"\n@end');
answerPackage(lastPackage("api").id, true);
check("another package waits its turn", /still being carried out/.test(answerPackage(lastPackage("web").id, true) ?? ""), true);
check("and stays waiting", waitingPackages().map((p) => p.lead), ["web"]);
for (let i = 0; i < 100 && lastPackage("api").state === "working"; i++) await sleep(100);
check("the command ran", lastPackage("api").state, "done");
for (const lead of [api, web]) if (lead.state === "working") await lead.end();

// Ending one team.
await api.end("@task a2: keep going");
const held = askLead(w("a2"), "Run the tests", "execute", { command: "npm test" });
await api.end('@package\nleft over\n@run node -e "0"\n@end');
const left = lastPackage("api").id;
unsetLead("api");
await sleep();
check("removing a lead removes only its team", [leads("api"), lastTeam().teams], [false, [{ lead: "web", workers: ["w1", "w2"] }]]);
check("its request goes to the user", await held, { verdict: "user" });
check("its waiting package is dropped", [answerPackage(left, true), lastPackage("api").state], ["that package is no longer waiting", "rejected"]);
check("the other package is untouched", waitingPackages().map((p) => p.lead), ["web"]);
check("it says what happens to the workers", sent.findLast((m) => m.type === "error").message, "api is no longer a lead. Its workers a1, a2 stay as ordinary agents in their own copies.");
check("the workers are still there", [agents.has("a1"), agents.has("a2")], [true, true]);
writeFileSync(join(w("a2").cwd, "late.txt"), "late\n");
await w("a2").end();
check("work under way is still committed", git(w("a2").cwd, "status", "--porcelain"), "");

agents.delete("w1");
snapshot();
await sleep();
check("a removed worker leaves its team", lastTeam().teams, [{ lead: "web", workers: ["w2"] }]);
agent("w1", repo);
check("a new agent of that name is nobody's worker", askLead(w("w1"), "x", "execute", { command: "npm test" }), null);
agents.delete("web");
snapshot();
await sleep();
check("removing the lead agent ends its team", [lastTeam().teams, lastTeam().lead, waitingPackages()], [[], "", []]);
check("and nothing is left saved", fileTeams().teams, []);

// The first start with an old file, then a second.
agents.clear();
taps.length = 0;
const old1 = agent("api", repo);
for (const name of ["a1", "a2", "w2"]) agent(name, join(home, "work", name), { folder: join(home, "work", name), home: repo, branch: `agent/${name}` });
agent("elsewhere", root, { folder: root, home: join(root, "another"), branch: "agent/elsewhere" });
agent("solo", repo);
const teamFile = join(home, "team.json");
writeFileSync(teamFile, JSON.stringify({ lead: "api", workerModel: "haiku" }));
const logged = [];
const log = console.log;
console.log = (line) => logged.push(line);
startTeam({ agents, send, spawnWorker }, taps);
console.log = log;
check("the first start adopts the old rule's workers", fileTeams(), { lead: "api", workerModel: "haiku", teams: [{ lead: "api", workers: ["a1", "a2", "w2"] }] });
check("one line in the log, naming them", [logged.length, /api keeps these workers: a1, a2, w2\./.test(logged[0] ?? "")], [1, true]);
check("one note to the lead only", [old1.notes.length, [...agents.values()].flatMap((a) => a.notes).length], [1, 1]);
check("an agent of another project is nobody's worker", askLead(agents.get("elsewhere"), "x", "execute", { command: "npm test" }), null);
const written = readFileSync(teamFile, "utf8");
agent("late", join(home, "work", "late"), { folder: join(home, "work", "late"), home: repo, branch: "agent/late" });
taps.length = 0;
startTeam({ agents, send, spawnWorker }, taps);
check("a second start changes nothing", [readFileSync(teamFile, "utf8") === written, old1.notes.length, teamMessages()[0].teams], [true, 1, [{ lead: "api", workers: ["a1", "a2", "w2"] }]]);
writeFileSync(teamFile, JSON.stringify({ lead: "api", teams: [] }));
taps.length = 0;
startTeam({ agents, send, spawnWorker }, taps);
check("a file with teams: [] is never moved", [old1.notes.length, teamMessages()[0].teams.flatMap((t) => t.workers)], [1, []]);

await sleep(100);
try {
  rmSync(root, { recursive: true, force: true }); // only the folder made above
} catch {
  console.log(`(left behind: ${root})`);
}
console.log(`${total - wrong} of ${total} team checks correct`);
process.exit(wrong ? 1 : 0);
