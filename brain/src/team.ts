import { exec, execFileSync } from "node:child_process";
import { existsSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import type { Agent } from "./agent.ts";
import type { BrainMessage, PackageInfo } from "./protocol.ts";
import { needsUser } from "./rules.ts";
import { DIR } from "./store.ts";
import { agentUsage, short } from "./usage.ts";
import { decide as gatekeeper, setGateModel } from "./gate.ts";
import { MAX_WORKERS, addLead, addWorker, checkTask, chooseAdopted, decisionsFor, isLead as leads, leadOf, packageLead, prune, readTeams, removeLead, routeDecision, teamEndedNotice, teamFields, teamList, workersOf, type Teams } from "./teams.ts";
import { workspaceState } from "./workspace.ts";

// Teams: a lead agent hands small tasks to workers, clears the harmless
// requests they make, and bundles everything that needs the user into one
// package to review. There can be several leads at once, each with its own
// workers and its own package. A worker belongs to the lead that created it;
// who belongs to whom is kept in teams.ts and saved in team.json.
//
// A lead drives all of this by writing plain lines in its replies, which the
// brain acts on when the lead's turn ends:
//
//   @task <worker>: <the task>        start or continue a worker
//   @allow <id>                       clear a worker's request (tier 2)
//   @deny <id> <why>                  refuse it
//   @ask <id>                         pass it to the user
//   @package                          everything is ready for the user:
//   <patch notes>                       the notes, then optionally
//   @run <command>                      commands to run in the main code
//   @end                                once the branches are merged
//
// The brain answers a lead with short messages: a worker's report when it
// finishes, a request to decide, the result of a package. Several are sent
// together when they pile up, so the lead spends as few turns as possible.
//
// What the lead can never do: clear a request that reaches outside a worker's
// copy, merge, or run anything in the main code. Those reach the user, the
// last two only inside a package the user approves as a whole.

const TEAM_FILE = join(DIR, "team.json");
const DECIDE_TIMEOUT_MS = 120_000;

// by: who decided, when it was not the lead.
type Verdict = { verdict: "allow" | "deny" | "user"; reason?: string; by?: string };

type Decision = {
  id: string;
  worker: string;
  title: string;
  detail: string;
  asked: boolean; // already shown to the lead
  resolve: (v: Verdict) => void;
  timer: NodeJS.Timeout;
};

export type TeamHooks = {
  agents: Map<string, Agent>;
  send: (msg: BrainMessage) => void;
  // Starts a worker in its own copy of the repository that contains `folder`,
  // with the given model and effort.
  spawnWorker: (name: string, folder: string, chosen: Record<string, string>) => Agent;
};

// Workers do small, well-described tasks, so they run on a cheaper, faster model
// at lower effort than the lead. Change these in ~/.nthplace/team.json
// ("workerModel", "workerEffort"), or per worker from its model control; a
// choice made there is remembered for that worker's name.
const DEFAULT_WORKER_MODEL = "sonnet";
const DEFAULT_WORKER_EFFORT = "medium";

// How hard a task is, as its lead judges it: `@task name (hard): ...`. It decides
// which model the worker runs on and how hard it thinks (the user's wish: the
// model should fit the task). Change what each level means in team.json
// (`levels`), for example { "hard": { "model": "fable", "effort": "high" } }.
//
//   easy     mechanical work that needs no judgement: the workers' model, low effort
//   normal   ordinary work (also when no level is given): the workers' model and effort
//   hard     work that needs design, or is easy to get subtly wrong: a stronger model, high effort
export type Level = "easy" | "normal" | "hard";
type Waiting = { task: string; level: Level; prepared?: boolean };

// The level a lead wrote in brackets, or null if the word is not a level.
export function readLevel(word: string | undefined): Level | null {
  const level = (word ?? "normal").trim().toLowerCase();
  return level === "easy" || level === "normal" || level === "hard" ? level : level === "" ? "normal" : null;
}

function levelChoice(level: Level): { model: string; effort: string } {
  const model = typeof saved.workerModel === "string" ? saved.workerModel : DEFAULT_WORKER_MODEL;
  const effort = typeof saved.workerEffort === "string" ? saved.workerEffort : DEFAULT_WORKER_EFFORT;
  const base = level === "easy" ? { model, effort: "low" } : level === "hard" ? { model: "opus", effort: "high" } : { model, effort };
  const own = saved.levels?.[level];
  return { model: typeof own?.model === "string" ? own.model : base.model, effort: typeof own?.effort === "string" ? own.effort : base.effort };
}

// The value of one of an agent's choices that a word names ("opus" finds the
// choice whose value or name has "opus" in it), or null if it has none, or the
// agent is not far enough along to say.
function choiceFor(agent: Agent, id: string, word: string): { now: string; want: string } | null {
  try {
    const option = agent.snapshot().options.find((o) => o.id === id);
    if (!option) return null;
    const lower = word.toLowerCase();
    const found = option.choices.find((c) => c.value.toLowerCase() === lower) ?? option.choices.find((c) => `${c.value} ${c.name}`.toLowerCase().includes(lower));
    return found ? { now: option.value, want: found.value } : null;
  } catch {
    return null;
  }
}
const MAX_DIFF_LINES = 400;

type Package = PackageInfo & { repo: string };

let hooks: TeamHooks;
let saved: { lead?: string | null; teams?: unknown; workerModel?: string; workerEffort?: string; freshAbove?: number; gatekeeper?: boolean; gatekeeperModel?: string; levels?: Partial<Record<Level, { model?: string; effort?: string }>> } = {};
let teams: Teams = new Map();
let nextId = 1; // requests and packages: unique across all teams
const turnText = new Map<string, string>(); // what each agent has said in its current turn
const lastState = new Map<string, string>();
const tasks = new Map<string, Waiting[]>(); // tasks waiting for a worker
const busyWith = new Map<string, string>(); // the task a worker is doing now
const reports = new Map<string, string[]>(); // lead -> waiting to be told to it
const decisions = new Map<string, Decision>();
const packages = new Map<string, Package>(); // lead -> its package, while it waits or is carried out
const briefs = new Map<string, number>(); // lead -> which brief is the current one

const LEAD_BRIEF = `You are the lead of a team inside Nthplace. You do not change files yourself. The user gives you a goal; you split it into small tasks, hand them to workers, and report back.

Write these on lines of their own. The system acts on them when your turn ends.

@task <worker-name>: <one small, complete task: what to change, where, and how to check it>
@task <worker-name> (easy): <a task that is mechanical>
@task <worker-name> (hard): <a task that needs design, or is easy to get subtly wrong>
@allow <id>
@deny <id> <why>
@ask <id>
@package
<patch notes for the user: what changed, what was checked, what you are unsure about>
@run <a command to run in the main code after merging, only if truly needed>
@end

How it works:
- A worker name is yours to choose (letters, digits, - or _). A new name starts a new worker in its own copy of the repository, so workers cannot overwrite each other. Reusing a name gives that worker a follow-up. Use at most ${MAX_WORKERS}, and usually one to three. There may be other leads with their own workers, and all of you share one set of names: pick names that say what the work is. A name that is taken is refused.
- Workers know nothing you do not tell them. Give each one everything it needs in the task itself.
- When a worker finishes you get a short report and its work is committed in its copy. Wait for reports; do not poll.
- You may be asked to decide a worker's request, shown as "[decide <id>]". These are commands that stay inside the worker's own copy. @allow only what is clearly safe and needed for its task. @deny what is not. @ask passes it to the user; use it whenever you are unsure.
- When the goal is met, send @package with honest patch notes. The user reviews the whole package once. If approved, the workers' branches are merged into the main code and any @run commands are run. You will be told the result.
- Say how hard a task is when it is not ordinary, in brackets after the worker's name. (easy) is mechanical work that needs no judgement: renaming, moving text, a test for code that exists, a change you have spelled out line by line. It runs the worker at low effort. (hard) is work that needs design or is easy to get subtly wrong: concurrency, security, a tricky algorithm, an interface others will build on. It puts the worker on a stronger model at high effort, which costs several times as much, so use it where the difference will show and nowhere else. Leave the brackets out for ordinary work. A worker moved to another model starts a new conversation.
- A worker whose conversation has grown long is given a fresh start before its next task, to save tokens: it keeps its copy and is reminded of its last tasks and reports, but remembers nothing else. So make every task complete in itself: say what to change, where, and how to check it, even in a follow-up.
- Keep your own replies short. The user reads them in a headset.`;

// The brief a lead is given, for a lead that is given a fresh start (fresh.ts).
export const leadBriefText = (): string => LEAD_BRIEF;

// For a lead that is given a fresh start: its workers, and what each last did.
export function teamLines(lead: string): string[] {
  return workersOf(teams, lead).map((name) => {
    const last = (done.get(name) ?? []).at(-1);
    const flat = (text: string, most: number) => text.replace(/\s+/g, " ").trim().slice(0, most);
    const doing = busyWith.has(name) ? `is working on: ${flat(busyWith.get(name)!, 300)}` : last ? `was last asked: ${flat(last.task, 300)}; it reported: ${flat(last.report, 400) || "(nothing)"}` : "has no task on record since the brain last started";
    return `${name} ${doing}`;
  });
}

// True while any worker of this lead is busy, has tasks waiting, or has a request waiting for a decision.
export function teamBusy(lead: string): boolean {
  return workersOf(teams, lead).some((name) => {
    const agent = hooks.agents.get(name);
    return busyWith.has(name) || (tasks.get(name)?.length ?? 0) > 0 || (agent ? agent.state === "working" || agent.state === "needs_approval" : false);
  });
}

// A worker whose conversation has grown past this many tokens is given a fresh
// start before its next task (0: never). Every step a worker takes rereads its
// whole conversation, and a task is complete in itself, so nothing is lost but
// the cost. Change it in team.json (`freshAbove`).
const DEFAULT_FRESH_ABOVE = 120_000;
// What each worker last did, to remind it with after a fresh start.
const done = new Map<string, { task: string; report: string }[]>();
const freshening = new Set<string>();

const WORKER_PREFIX = (name: string) =>
  `You are "${name}", a worker in a team. You are in your own copy of the repository, so your changes cannot disturb anyone. Do only the task below. Do not push, merge, or work outside this folder. Your changes are committed for you when you finish. End with a report of at most four short lines: what you changed, what you checked, and anything you are unsure about.\n\nTask: `;

function gitSays(folder: string, ...args: string[]): string | null {
  try {
    return execFileSync("git", ["-C", folder, "rev-parse", ...args], { encoding: "utf8", windowsHide: true, stdio: ["ignore", "pipe", "ignore"] }).trim();
  } catch {
    return null;
  }
}

const repoOf = (folder: string) => gitSays(folder, "--show-toplevel");

// The same answer for a repository and every copy made of it.
const sharedGit = (folder: string) => gitSays(folder, "--path-format=absolute", "--git-common-dir")?.toLowerCase();

function sameFolder(a: string, b: string): boolean {
  return a.replace(/\\/g, "/").toLowerCase() === b.replace(/\\/g, "/").toLowerCase();
}

// A lead's workers that are running.
function workers(lead: string): Agent[] {
  return workersOf(teams, lead).flatMap((name) => hooks.agents.get(name) ?? []);
}

function idle(agent: Agent): boolean {
  return agent.state === "idle" || agent.state === "done";
}

// Keeps a line to tell a lead.
function report(lead: string, line: string): void {
  const waiting = reports.get(lead) ?? [];
  waiting.push(line);
  reports.set(lead, waiting);
}

function save(): void {
  try {
    saved.teams = teamList(teams);
    saved.lead = teams.keys().next().value ?? null; // for an older brain, which knows one lead
    writeFileSync(TEAM_FILE, JSON.stringify(saved, null, 2) + "\n");
  } catch {
    // Not fatal: the teams just are not remembered across a restart.
  }
}

type TeamEvent = { event?: string; from?: string; to?: string; agent?: string; by?: string; text?: string };

// `about`: the lead an event concerns.
function teamMessage(about?: string, event: TeamEvent = {}): BrainMessage {
  return { type: "team", ...teamFields(teams, about), ...event };
}

function packageMessage(pack: Package): BrainMessage {
  const { repo: _repo, ...rest } = pack;
  return { type: "package", package: { ...rest } };
}

// What a viewer that has just connected needs to know: every team, then every
// package still held. Waiting ones go last, so a viewer that shows only one
// package ends on one it can answer.
export function teamMessages(): BrainMessage[] {
  const held = [...packages.values()].sort((a, b) => Number(a.state === "waiting") - Number(b.state === "waiting"));
  return [teamMessage(), ...held.map(packageMessage)];
}

export function waitingPackages(): PackageInfo[] {
  return teamMessages().flatMap((m) => (m.type === "package" && m.package.state === "waiting" ? [m.package] : []));
}

function announce(): void {
  for (const message of teamMessages()) hooks.send(message);
}

// Forgets agents that are gone: their team or place in one, tasks and requests.
function dropMissing(): boolean {
  const gone = prune(teams, (name) => hooks.agents.has(name));
  for (const name of [...tasks.keys(), ...busyWith.keys(), ...gone.workers]) {
    if (hooks.agents.has(name)) continue;
    tasks.delete(name);
    busyWith.delete(name);
    turnText.delete(name);
    lastState.delete(name);
  }
  // A request from an agent that is gone has nobody left to act on it.
  for (const decision of [...decisions.values()]) {
    if (hooks.agents.has(decision.worker)) continue;
    decisions.delete(decision.id);
    clearTimeout(decision.timer);
    decision.resolve({ verdict: "deny" });
  }
  for (const team of gone.leads) endTeam(team.lead, team.workers, true);
  return gone.leads.length > 0 || gone.workers.length > 0;
}

// A worker leaving its team: no more tasks, and its requests go to the user.
function release(worker: string): void {
  tasks.delete(worker);
  for (const decision of [...decisions.values()]) if (decision.worker === worker) settle(decision, { verdict: "user" });
}

// Tidies up after a team that is over. Its workers stay as ordinary agents in
// their copies; the task one is doing now is still committed when it ends.
function endTeam(lead: string, former: string[], gone: boolean): void {
  for (const worker of former) release(worker);
  reports.delete(lead);
  briefs.delete(lead);
  // An approved package is already being carried out, and is left to finish.
  const pack = packages.get(lead);
  const dropped = pack && pack.state === "waiting" ? pack : null;
  if (dropped) {
    packages.delete(lead);
    dropped.state = "rejected";
    dropped.result = `${lead} is no longer a lead, so this package was dropped. Nothing was merged.`;
  }
  // Sent a moment later: this can run while a snapshot is on its way out.
  setTimeout(() => {
    if (dropped) hooks.send(packageMessage(dropped));
    hooks.send({ type: "error", message: teamEndedNotice(lead, former, gone) });
  }, 0);
}

export function startTeam(teamHooks: TeamHooks, taps: ((msg: BrainMessage) => void)[]): void {
  hooks = teamHooks;
  try {
    const read = JSON.parse(readFileSync(TEAM_FILE, "utf8"));
    if (read && typeof read === "object") saved = read;
  } catch {
    // No team yet.
  }
  teams = readTeams(saved);
  // Names with no agent behind them any more are dropped.
  const gone = prune(teams, (name) => hooks.agents.has(name));
  const dropped = [...gone.leads.map((team) => team.lead), ...gone.workers];
  if (dropped.length) console.log(`  teams: dropped ${dropped.join(", ")}, no longer here`);
  // Saving writes the new form, so an older file is moved over only once.
  if (adoptOldTeam() || dropped.length) save();

  taps.push((msg) => {
    if (msg.type === "snapshot") {
      if (dropMissing()) save();
      // Viewers rebuild from a snapshot, so tell them the teams again after it.
      setTimeout(announce, 0);
      return;
    }
    if (msg.type === "output") {
      if (msg.kind === "agent" && msg.text) turnText.set(msg.agent, (turnText.get(msg.agent) ?? "") + msg.text);
      return;
    }
    if (msg.type !== "state") return;
    const before = lastState.get(msg.agent);
    lastState.set(msg.agent, msg.state);
    if (msg.state === "working" && before !== "working" && before !== "needs_approval") turnText.set(msg.agent, "");
    const finished = (msg.state === "done" || msg.state === "idle" || msg.state === "error") && (before === "working" || before === "needs_approval");
    if (!finished) return;
    // Act after the state change has gone out to viewers.
    const name = msg.agent;
    const failed = msg.state === "error";
    setTimeout(() => {
      // A turn spent on a task is a worker's, even if the agent has since been made a lead.
      if (busyWith.has(name)) onWorkerTurnEnd(name, failed);
      else if (leads(teams, name)) onLeadTurnEnd(name);
    }, 0);
  });
}

// Keeps today's workers when team.json is from before several leads. Every agent
// from last time is already here: index.ts makes them all, with their copies,
// before it calls startTeam. (The guide may come later; it is nobody's worker.)
function adoptOldTeam(): boolean {
  const boss = typeof saved.lead === "string" ? hooks.agents.get(saved.lead) : undefined;
  // The map keeps the order agents were added in, which is saved across restarts.
  const running = [...hooks.agents.values()].map((a) => ({ name: a.name, home: a.workspace?.home ?? null }));
  const choice = chooseAdopted(saved, teams, running, boss && !("teams" in saved) ? repoOf(boss.cwd) : null);
  if (!boss || !choice) return false;
  for (const worker of choice.adopted) addWorker(teams, choice.lead, worker);
  const over = choice.left.length ? ` Over the limit of ${MAX_WORKERS}, so now ordinary agents: ${choice.left.join(", ")}.` : "";
  const line = `Teams are now saved by name. ${choice.lead} keeps these workers: ${choice.adopted.join(", ") || "none"}.${over}`;
  console.log(`  teams: ${line}`);
  boss.note(line);
  return true;
}

export function isLead(name: string): boolean {
  return leads(teams, name);
}

// Makes an agent a lead, beside any others, and gives it its brief.
export function setLead(name: string, brief = false): void {
  // A lead's brief and its judging of requests were only tried with Claude Code (kinds.ts).
  const kind = hooks.agents.get(name)?.kind;
  if (kind && kind !== "claude") {
    hooks.send({ type: "error", message: `${name} cannot be a lead: for now a lead must be a Claude Code agent.` });
    return;
  }
  const was = addLead(teams, name);
  if (was) {
    release(name);
    hooks.send({ type: "error", message: `${name} is now a lead, so it is no longer a worker of ${was}.` });
  }
  save();
  if (brief) {
    const mine = (briefs.get(name) ?? 0) + 1;
    briefs.set(name, mine);
    const tryBrief = (attempt: number) => {
      const boss = hooks.agents.get(name);
      if (!boss || !leads(teams, name) || briefs.get(name) !== mine) return;
      if (idle(boss)) return void safePrompt(boss, LEAD_BRIEF + "\n\nReply with one line saying you are ready, and wait for the user's goal.");
      if (attempt < 60) setTimeout(() => tryBrief(attempt + 1), 1000);
    };
    tryBrief(0);
  }
  announce();
}

// Stops an agent being a lead. Only its team ends.
export function unsetLead(name: string): void {
  const former = removeLead(teams, name);
  if (!former) return;
  endTeam(name, former, false);
  save();
  announce();
}

function safePrompt(agent: Agent, text: string): boolean {
  try {
    agent.prompt(text);
    return true;
  } catch {
    return false;
  }
}

// --- a lead's turn ended: act on what it wrote ---------------------------------

function onLeadTurnEnd(name: string): void {
  const boss = hooks.agents.get(name);
  if (!boss) return;
  const text = turnText.get(name) ?? "";
  turnText.set(name, "");
  const lines = text.split(/\r?\n/);
  const problems: string[] = [];

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i]!.trim().replace(/^[`*>\s]+/, "");
    let match: RegExpExecArray | null;

    if ((match = /^@task\s+([^:\s(]+)\s*(?:\(([^)]*)\))?\s*:\s*(.+)$/.exec(line))) {
      const level = readLevel(match[2]);
      if (!level) problems.push(`"(${match[2]})" after ${match[1]} is not a level; use (easy), (normal) or (hard), or leave it out. The task was given as normal.`);
      giveTask(boss, match[1]!, match[3]!, level ?? "normal", problems);
    } else if ((match = /^@(allow|deny|ask)\s+(\S+)\s*(.*)$/.exec(line))) {
      const routed = routeDecision(teams, name, match[2]!, decisions);
      if (!routed.ok) problems.push(routed.problem);
      else settle(routed.decision, { verdict: match[1] === "allow" ? "allow" : match[1] === "deny" ? "deny" : "user", reason: match[3] || undefined });
    } else if (/^@package\b/.test(line)) {
      const notes: string[] = [];
      const commands: string[] = [];
      for (i++; i < lines.length && !/^\s*@end\b/.test(lines[i]!); i++) {
        const run = /^\s*@run\s+(.+)$/.exec(lines[i]!);
        if (run) commands.push(run[1]!.trim());
        else notes.push(lines[i]!);
      }
      makePackage(boss, notes.join("\n").trim(), commands.slice(0, 5), problems);
    }
  }
  if (problems.length) report(name, "[system] " + problems.join(" "));
  tellLead(name);
}

function giveTask(boss: Agent, worker: string, task: string, level: Level, problems: string[]): void {
  const check = checkTask(teams, boss.name, worker, hooks.agents.has(worker));
  if (!check.ok) return void problems.push(check.problem);
  if (check.isNew) {
    // A copy kept from an earlier agent of this name is reused, so it must be of the same project.
    const kept = join(DIR, "work", worker);
    if (existsSync(join(kept, ".git")) && sharedGit(kept) !== sharedGit(boss.cwd)) {
      return void problems.push(`A copy of another project is still kept under the name "${worker}"; pick another name.`);
    }
    try {
      // It starts on the model and effort its first task calls for.
      hooks.spawnWorker(worker, boss.cwd, levelChoice(level));
    } catch (e) {
      return void problems.push(`Could not start "${worker}": ${e instanceof Error ? e.message : e}`);
    }
    addWorker(teams, boss.name, worker);
    save();
  }
  const queue = tasks.get(worker) ?? [];
  // A new worker was started for this task, so it needs no preparing.
  queue.push({ task, level, prepared: check.isNew });
  tasks.set(worker, queue);
  hooks.send(teamMessage(boss.name, { event: "task", from: boss.name, to: worker, text: (level === "normal" ? "" : `(${level}) `) + task.slice(0, 200) }));
  feed(worker);
}

// Gives a worker its next task once it is free. A worker that is still
// starting is tried again shortly.
function feed(worker: string, attempt = 0): void {
  const agent = hooks.agents.get(worker);
  const queue = tasks.get(worker);
  if (!agent || !queue || !queue.length || busyWith.has(worker)) return;
  if (!idle(agent)) {
    if (attempt < 90) setTimeout(() => feed(worker, attempt + 1), 1000);
    return;
  }
  // Between tasks is the one moment a worker can be made ready for the next at no cost
  // to its work: put on the model and effort the task calls for, and given a new
  // conversation if it changes model or its old one has grown long.
  if (freshening.has(worker)) return;
  const next = queue[0]!;
  if (!next.prepared) {
    next.prepared = true; // once only, whatever comes of it, so a failure cannot loop
    const want = levelChoice(next.level);
    const model = choiceFor(agent, "model", want.model);
    const limit = typeof saved.freshAbove === "number" ? saved.freshAbove : DEFAULT_FRESH_ABOVE;
    const context = limit > 0 ? agentUsage(worker, agent.sessionId, undefined, undefined, agent.kind).context : 0;
    const changeModel = model !== null && model.now !== model.want;
    const tooLong = limit > 0 && context > limit;
    const effort = choiceFor(agent, "effort", want.effort);
    if (changeModel || tooLong || (effort !== null && effort.now !== effort.want)) {
      freshening.add(worker);
      (async () => {
        if (changeModel) await agent.setOption("model", model!.want);
        // In another model the whole conversation would be stored again, so it starts a new one, as it does when one has grown long.
        if (changeModel || tooLong) {
          await agent.fresh(
            changeModel
              ? `A fresh start: this task is marked ${next.level}, so the worker moves to another model, and starts a new conversation there. It keeps its copy of the repository; it is reminded of its last tasks.`
              : `A fresh start to save tokens: this worker's conversation had grown to ${short(context)} tokens, all of it reread at every step. It keeps its copy of the repository; it is reminded of its last tasks.`,
          );
          recalled.add(worker);
        }
        // Which efforts there are depends on the model, so this comes last.
        const after = choiceFor(agent, "effort", want.effort);
        if (after !== null && after.now !== after.want) await agent.setOption("effort", after.want);
      })()
        .catch((e) => console.error(`  ${worker} could not be made ready for its task: ${e instanceof Error ? e.message : e}`))
        .finally(() => {
          freshening.delete(worker);
          feed(worker);
        });
      return;
    }
  }
  queue.shift();
  if (safePrompt(agent, WORKER_PREFIX(worker) + (recalled.has(worker) ? recall(worker) : "") + next.task)) {
    busyWith.set(worker, next.task);
    recalled.delete(worker);
  } else queue.unshift(next);
}

// Workers that have just had a fresh start and are owed a reminder with their next task.
const recalled = new Set<string>();

// What a worker is told of its earlier work after a fresh start. It goes in
// front of the task, so the task's own words still end the prompt.
function recall(worker: string): string {
  const past = done.get(worker) ?? [];
  const lines = past.map((p) => `- You were asked: ${p.task.replace(/\s+/g, " ").slice(0, 500)}\n  You reported: ${p.report.replace(/\s+/g, " ").slice(0, 600) || "(nothing)"}`);
  return (
    "(Your earlier conversation was put away to save tokens, so you do not remember it. Your copy of the repository is as you left it, with your work committed in it: `git log --oneline -8` shows what you did." +
    (lines.length ? " Your last tasks, the newest last:\n" + lines.join("\n") : "") +
    ")\n\nNow: "
  );
}

// --- a worker's turn ended: keep its work and tell its lead --------------------

function onWorkerTurnEnd(name: string, failed: boolean): void {
  const agent = hooks.agents.get(name);
  const task = busyWith.get(name);
  if (!agent || task === undefined) return;
  busyWith.delete(name);
  // Kept to remind the worker with, should it be given a fresh start.
  const past = done.get(name) ?? [];
  past.push({ task, report: turnText.get(name) ?? "" });
  done.set(name, past.slice(-3));
  if (!agent.workspace) return;
  const lead = leadOf(teams, name); // none if its team has ended since

  // Commit what it did, in its own copy, so the work is kept and can be merged.
  const folder = agent.workspace.folder;
  let committed = false;
  try {
    if (execFileSync("git", ["-C", folder, "status", "--porcelain"], { encoding: "utf8", windowsHide: true }).trim()) {
      execFileSync("git", ["-C", folder, "add", "-A"], { windowsHide: true, stdio: "ignore" });
      const subject = `${name}: ${task.replace(/\s+/g, " ").slice(0, 60)}`;
      execFileSync("git", ["-C", folder, "-c", `user.name=Nthplace worker ${name}`, "-c", "user.email=worker@nthplace.local", "commit", "-q", "-m", subject], { windowsHide: true, stdio: "ignore" });
      committed = true;
    }
  } catch (e) {
    if (lead) report(lead, `[system] Could not commit ${name}'s work: ${e instanceof Error ? e.message.split("\n")[0] : e}`);
  }
  if (!lead) return;

  const state = workspaceState(agent.workspace);
  const said = (turnText.get(name) ?? "").trim().replace(/\n{3,}/g, "\n\n").slice(-700) || "(it said nothing)";
  const files = state.files.length ? state.files.slice(0, 8).join(", ") + (state.files.length > 8 ? `, +${state.files.length - 8} more` : "") : "none";
  report(lead, `[report] ${name} ${failed ? "FAILED" : "finished"}${committed ? "" : " (no new changes)"}.\n${said}\nFiles its branch changes: ${files}`);
  turnText.set(name, "");
  feed(name);
  tellLead(lead);
}

// Sends a lead everything that is waiting for it, in one message, when it is free.
function tellLead(lead: string, attempt = 0): void {
  const boss = leads(teams, lead) ? hooks.agents.get(lead) : undefined;
  const asks = decisionsFor(teams, lead, decisions).filter((d) => !d.asked);
  const waiting = reports.get(lead) ?? [];
  if (!boss || (!waiting.length && !asks.length)) return;
  if (!idle(boss)) {
    if (attempt < 600) setTimeout(() => tellLead(lead, attempt + 1), 1000);
    return;
  }
  const parts: string[] = [];
  for (const d of asks) parts.push(`[decide ${d.id}] ${d.worker} asks: ${d.title}\n${d.detail}\nAnswer @allow ${d.id}, @deny ${d.id} <why>, or @ask ${d.id}.`);
  parts.push(...waiting);
  if (!safePrompt(boss, parts.join("\n\n"))) return void setTimeout(() => tellLead(lead, attempt + 1), 1000);
  for (const d of asks) d.asked = true;
  reports.delete(lead);
}

// --- tier 2: a lead decides a worker's request ---------------------------------

// Called for a request the rules did not clear. Returns null when it must go to
// the user: the agent is nobody's worker, or the request reaches outside its
// copy. Only the worker's own lead is asked.
export function askLead(agent: Agent, title: string, toolKind: string | null, rawInput: unknown): Promise<Verdict> | null {
  const lead = leadOf(teams, agent.name);
  if (!lead || !hooks.agents.has(lead) || !agent.workspace) return null;
  if (needsUser(agent.workspace.folder, toolKind, rawInput)) return null;
  const input = (rawInput && typeof rawInput === "object" ? rawInput : {}) as Record<string, unknown>;
  const detail = typeof input.command === "string" ? input.command.slice(0, 400) : JSON.stringify(input).slice(0, 400);
  // First the gatekeeper: a small conversation of its own, so that the lead's long one
  // is not read again for every harmless command (gate.ts). What it is unsure of goes
  // to the lead as before. Switch it off with "gatekeeper": false in team.json.
  if (saved.gatekeeper === false) return toLead(agent, lead, title, detail);
  if (typeof saved.gatekeeperModel === "string") setGateModel(saved.gatekeeperModel);
  const full = typeof input.command === "string" ? input.command : JSON.stringify(input);
  return gatekeeper({ worker: agent.name, folder: agent.workspace.folder, task: busyWith.get(agent.name) ?? "", title, toolKind, detail: full }).then((answer) => {
    if (answer.verdict === "lead") return toLead(agent, lead, title, detail);
    hooks.send(teamMessage(lead, { event: answer.verdict === "allow" ? "cleared" : "refused", agent: agent.name, by: "gatekeeper", text: title }));
    return { verdict: answer.verdict, reason: answer.reason, by: "gatekeeper" };
  });
}

// A worker's request that its lead must decide: it waits in the lead's next turn.
function toLead(agent: Agent, lead: string, title: string, detail: string): Promise<Verdict> {
  return new Promise((resolve) => {
    const id = `r${nextId++}`;
    const decision: Decision = {
      id,
      worker: agent.name,
      title,
      detail,
      asked: false,
      resolve,
      // A lead that is busy or silent must not leave a worker stuck: the user is asked instead.
      timer: setTimeout(() => settle(decision, { verdict: "user" }), DECIDE_TIMEOUT_MS),
    };
    decisions.set(id, decision);
    tellLead(lead);
  });
}

function settle(decision: Decision, verdict: Verdict): void {
  if (!decisions.delete(decision.id)) return;
  clearTimeout(decision.timer);
  if (verdict.verdict !== "user") {
    const event = verdict.verdict === "allow" ? "cleared" : "refused";
    hooks.send(teamMessage(leadOf(teams, decision.worker) ?? undefined, { event, agent: decision.worker, by: "lead", text: decision.title }));
  }
  decision.resolve(verdict);
}

// --- tier 3: one package for the user -----------------------------------------

function makePackage(boss: Agent, notes: string, commands: string[], problems: string[]): void {
  const repo = repoOf(boss.cwd);
  if (!repo) return void problems.push("The package could not be made: your folder is not a git repository.");
  const before = packages.get(boss.name);
  if (before?.state === "working") return void problems.push("Your last package is still being carried out; send the next one after its result.");
  const merges = workers(boss.name)
    .filter((w) => w.workspace)
    .map((w) => ({ worker: w.name, branch: w.workspace!.branch, ...workspaceState(w.workspace!) }))
    .filter((m) => m.ahead.length > 0)
    .map((m) => ({ worker: m.worker, branch: m.branch, commits: m.ahead.slice(0, 12), files: m.files.slice(0, 40), diff: branchDiff(repo, m.branch) }));
  if (!merges.length && !commands.length) return void problems.push("The package is empty: no worker has committed work that the main code lacks.");
  // A lead has one package waiting: a new one takes the old one's place.
  if (before) {
    before.state = "rejected";
    before.result = `Replaced by a newer package from ${boss.name}.`;
    hooks.send(packageMessage(before));
  }
  const pack: Package = { id: `p${nextId++}`, lead: boss.name, notes: notes || "(the lead wrote no notes)", merges, commands, state: "waiting", result: "", repo };
  packages.set(boss.name, pack);
  hooks.send(packageMessage(pack));
}

// The line-by-line changes a branch would bring into the main code, so the user
// can check the lead's notes against what was actually done.
function branchDiff(repo: string, branch: string): string {
  try {
    const text = execFileSync("git", ["-C", repo, "diff", "--no-color", `HEAD...${branch}`], { encoding: "utf8", windowsHide: true, maxBuffer: 8 * 1024 * 1024, stdio: ["ignore", "pipe", "ignore"] });
    const lines = text.split(/\r?\n/);
    if (lines.length <= MAX_DIFF_LINES) return text.trimEnd();
    return lines.slice(0, MAX_DIFF_LINES).join("\n") + `\n... ${lines.length - MAX_DIFF_LINES} more lines not shown`;
  } catch {
    return "(the changes could not be read)";
  }
}

// The user's answer to the package. Approving merges every branch in it and
// then runs its commands, in the main code. Nothing else can do either.
export function answerPackage(id: string, approve: boolean, note = ""): string | null {
  const owner = packageLead(packages, id);
  const pack = owner === null ? undefined : packages.get(owner);
  if (!pack || pack.state !== "waiting") return "that package is no longer waiting";
  if (!approve) {
    pack.state = "rejected";
    hooks.send(packageMessage(pack));
    packages.delete(pack.lead);
    const words = note.replace(/s+/g, " ").trim().slice(0, 600);
    report(pack.lead, words ? `[package] The user sent the package back with this note: ${words}
Nothing was merged. Act on the note, then send a new package.` : "[package] The user rejected the package. Ask what they want changed.");
    tellLead(pack.lead);
    return null;
  }
  // Merging while another package's commands run could change files beneath them.
  const busy = [...packages.values()].find((p) => p.state === "working" && sameFolder(p.repo, pack.repo));
  if (busy) return `${busy.lead}'s package is still being carried out in the same project; approve this one when it has finished`;

  pack.state = "working";
  hooks.send(packageMessage(pack));
  const log: string[] = [];
  let ok = true;
  const git = (...args: string[]) => execFileSync("git", ["-C", pack.repo, ...args], { encoding: "utf8", windowsHide: true, stdio: ["ignore", "pipe", "pipe"] }).trim();

  try {
    // Changes to tracked files in the main code could be lost or tangled by a merge.
    const dirty = git("status", "--porcelain", "--untracked-files=no");
    if (dirty) throw new Error(`the main code has uncommitted changes (${dirty.split("\n").length} file(s)); commit or put them aside first`);
    for (const merge of pack.merges) {
      try {
        git("-c", "user.name=Nthplace", "-c", "user.email=nthplace@nthplace.local", "merge", "--no-ff", "-m", `Merge ${merge.branch}: ${pack.notes.split("\n")[0]!.slice(0, 60)}`, merge.branch);
        log.push(`merged ${merge.branch}`);
      } catch (e) {
        try { git("merge", "--abort"); } catch { /* nothing to abort */ }
        throw new Error(`${merge.branch} does not merge cleanly (it conflicts with the main code or an earlier branch). Nothing from it was merged.`);
      }
    }
  } catch (e) {
    ok = false;
    log.push(e instanceof Error ? e.message : String(e));
  }

  const finish = () => {
    pack.state = ok ? "done" : "failed";
    pack.result = log.join("\n");
    hooks.send(packageMessage(pack));
    packages.delete(pack.lead);
    if (!leads(teams, pack.lead)) return;
    report(pack.lead, `[package] The user approved the package. Result: ${ok ? "everything went through" : "it did NOT fully go through"}.\n${pack.result}`);
    tellLead(pack.lead);
  };

  // Commands run one after another, only if the merges went through.
  const runNext = (index: number) => {
    if (!ok || index >= pack.commands.length) return finish();
    const command = pack.commands[index]!;
    exec(command, { cwd: pack.repo, timeout: 15 * 60 * 1000, windowsHide: true, maxBuffer: 4 * 1024 * 1024 }, (error, stdout, stderr) => {
      const tail = (stdout + stderr).trim().split(/\r?\n/).slice(-6).join("\n");
      if (error) {
        ok = false;
        log.push(`FAILED: ${command}\n${tail}`);
      } else {
        log.push(`ran: ${command}${tail ? "\n" + tail : ""}`);
      }
      runNext(index + 1);
    });
  };
  runNext(0);
  return null;
}
