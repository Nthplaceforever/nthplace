import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import type { Agent } from "./agent.ts";
import { findFolders } from "./folders.ts";
import type { BrainMessage } from "./protocol.ts";
import { DIR } from "./store.ts";
import { setLead } from "./team.ts";

// The guide: an agent that is always there to help the user get going. It asks
// what they want to do, knows which project folders exist on this PC, and
// starts the right agent in the right place, so the user never has to know a
// path or remember how Nthplace works.
//
// Like a lead, it acts by writing plain lines in its replies:
//
//   @start <name> in <folder>           start an agent working alone
//   @start <name> in <folder> as lead   start a lead that runs a team
//   @folders                            ask for a fresh list of projects
//
// It changes no files and runs nothing itself. Starting an agent is safe to do
// on its word: an agent can do nothing without the usual approvals, and the
// user can remove it.

export const GUIDE = "guide";
const GUIDE_FILE = join(DIR, "guide.json");
const GUIDE_HOME = join(DIR, "guide"); // an empty folder: the guide has no project of its own
const NAME = /^[A-Za-z0-9_-]{1,32}$/;

export type GuideHooks = {
  agents: Map<string, Agent>;
  send: (msg: BrainMessage) => void;
  startAgent: (name: string, folder: string, chosen?: Record<string, string>) => Agent;
};

let hooks: GuideHooks;
const turnText = new Map<string, string>();
const lastState = new Map<string, string>();

function projectList(): string {
  const inUse = [...hooks.agents.values()].filter((a) => a.name !== GUIDE && !a.workspace).map((a) => a.cwd);
  const folders = findFolders(inUse);
  if (!folders.length) return "(no project folders were found; the user will have to say where their work is)";
  return folders
    .slice(0, 30)
    .map((f) => `- ${f.name}   ${f.path}${f.inUse ? "   (an agent is working here now)" : ""}`)
    .join("\n");
}

function brief(): string {
  return `You are the guide inside Nthplace, a tool for running AI coding agents from a VR headset. The user is wearing the headset and may be new to this. Your job is to help them get started and unstuck. You do not write code, change files or run commands, and you should not use tools: everything you need is below.

Keep every reply to a few short lines; it is read in a headset. Ask one question at a time. Use plain words. Plain text only: no asterisks, backticks or other markdown, because the headset shows them as they are.

What the user usually needs:
1. They say what they want to make or change.
2. You work out which project it belongs to. These are the projects on this PC, most recently used first:
${projectList()}
3. You start an agent there for them, by writing one of these on a line of its own:
@start <name> in <full folder path>
@start <name> in <full folder path> as lead
Choose a short name (letters, digits, - or _) that says what the agent is for. Use "as lead" when they want something built or changed: a lead splits the work among workers and brings the user one package to approve. Use a plain agent for questions, exploring, or one small change. Confirm the project with the user first unless it is obvious.
4. You tell them what happens next, in one or two lines.

If none of the projects fits, ask where the work is, or write @folders on its own line to get a fresh list.

How Nthplace works, for when they ask:
- Each agent is a shape with a screen under it. Look at one and press Enter (or pinch) to select it; then type and press Enter to talk to it.
- Ctrl+K opens a menu of everything they can do. Ctrl+I shows what is waiting for their answer.
- An agent asks before it changes anything outside its own copy. A lead's finished work arrives as one package: Ctrl+I, read it, Y to approve or N to reject.
- A lead is a five-dimensional shape; its workers are small cubes circling it.
- Ctrl+D switches between the dark room and seeing the real room. Ctrl+R brings everything back in front of them.

Start now by greeting the user in one line and asking what they would like to work on.`;
}

function idle(agent: Agent): boolean {
  return agent.state === "idle" || agent.state === "done";
}

function tell(text: string, attempt = 0): void {
  const guide = hooks.agents.get(GUIDE);
  if (!guide) return;
  if (!idle(guide)) {
    if (attempt < 120) setTimeout(() => tell(text, attempt + 1), 1000);
    return;
  }
  try {
    guide.prompt(text);
  } catch {
    if (attempt < 120) setTimeout(() => tell(text, attempt + 1), 1000);
  }
}

function wanted(): boolean {
  try {
    return JSON.parse(readFileSync(GUIDE_FILE, "utf8")).wanted !== false;
  } catch {
    return true;
  }
}

function setWanted(value: boolean): void {
  try {
    writeFileSync(GUIDE_FILE, JSON.stringify({ wanted: value }) + "\n");
  } catch {
    // Not fatal.
  }
}

// Makes sure there is a guide, unless the user removed it. A guide that was
// restored with its conversation is left as it is; a new one is given its brief.
export function ensureGuide(force = false): void {
  const existing = hooks.agents.get(GUIDE);
  if (existing) {
    existing.refuseTools = true; // a guide brought back from last time
    return;
  }
  if (!force && !wanted()) return;
  setWanted(true);
  mkdirSync(GUIDE_HOME, { recursive: true });
  try {
    // A guide only talks, so it runs on a cheaper model at lower effort.
    hooks.startAgent(GUIDE, GUIDE_HOME, { model: "sonnet", effort: "medium" }).refuseTools = true;
  } catch (e) {
    console.error(`  could not start the guide: ${e instanceof Error ? e.message : e}`);
    return;
  }
  tell(brief());
}

// The user removed the guide: do not bring it back by itself.
export function guideRemoved(): void {
  setWanted(false);
}

export function startGuide(guideHooks: GuideHooks, taps: ((msg: BrainMessage) => void)[]): void {
  hooks = guideHooks;
  taps.push((msg) => {
    if (msg.type === "output") {
      if (msg.agent === GUIDE && msg.kind === "agent" && msg.text) turnText.set(GUIDE, (turnText.get(GUIDE) ?? "") + msg.text);
      return;
    }
    if (msg.type !== "state" || msg.agent !== GUIDE) return;
    const before = lastState.get(GUIDE);
    lastState.set(GUIDE, msg.state);
    if (msg.state === "working" && before !== "working" && before !== "needs_approval") turnText.set(GUIDE, "");
    if ((msg.state === "done" || msg.state === "idle") && (before === "working" || before === "needs_approval")) setTimeout(onTurnEnd, 0);
  });
  // After the agents from last time have been brought back.
  setTimeout(() => ensureGuide(), 1500);
}

function onTurnEnd(): void {
  const text = turnText.get(GUIDE) ?? "";
  turnText.set(GUIDE, "");
  const problems: string[] = [];
  let refresh = false;

  for (const raw of text.split(/\r?\n/)) {
    const line = raw.trim().replace(/^[`*>\s]+/, "").replace(/[`*]+$/, "");
    if (/^@folders\b/.test(line)) {
      refresh = true;
      continue;
    }
    const match = /^@start\s+(\S+)\s+in\s+(.+?)(\s+as\s+lead)?$/i.exec(line);
    if (!match) continue;
    const name = match[1]!;
    const folder = match[2]!.trim().replace(/^["']|["']$/g, "");
    const asLead = !!match[3];
    if (!NAME.test(name) || name === GUIDE) {
      problems.push(`"${name}" cannot be used as a name; use letters, digits, - or _.`);
      continue;
    }
    try {
      const agent = hooks.startAgent(name, folder);
      if (asLead) setLead(agent.name, true);
      // Shown to the user as a brief notice in the headset and on the dashboard.
      hooks.send({ type: "error", message: `The guide started ${name}${asLead ? " as a lead" : ""} in ${agent.cwd}.` });
    } catch (e) {
      problems.push(`Could not start "${name}": ${e instanceof Error ? e.message : e}`);
    }
  }

  if (problems.length) tell("[system] " + problems.join(" ") + " Tell the user briefly and try again or ask them.");
  else if (refresh) tell("[system] The projects on this PC now, most recently used first:\n" + projectList());
}
