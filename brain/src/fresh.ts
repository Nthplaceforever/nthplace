import type { Agent } from "./agent.ts";
import type { BrainMessage, OutputEntry } from "./protocol.ts";

// A fresh start: an agent's conversation is put away and a new one begun in the
// same folder, so that it stops carrying a long history into every step.
//
// What it saves. Every reply an agent makes reads its whole conversation again.
// While the conversation's stored copy is fresh (an hour after the last reply,
// for a main conversation on a subscription) that reading is cheap. Once it has
// run out, the next prompt stores the whole conversation again, which costs 50
// to 80 times as much: for a 300,000-token lead, as much as 80 ordinary replies.
// A new conversation starts at about 45,000 tokens. Nothing an agent has done
// is lost by starting again: its files, its commits and its copy of the
// repository stay as they are. What goes is its memory of the conversation, so
// the new one starts from a handoff note.
//
// Who writes the note depends on whether the agent is warm:
//
//   warm   (it replied within the hour) The agent is asked for the note. That
//          costs one more reply at the cheap rate, and the note is its own.
//   cold   (its stored conversation has run out) Asking it would be the very
//          rebuild this is meant to avoid. So the brain writes the note from
//          the record: what it was last asked, what it last said, and for a
//          lead, its workers and what each last did. No tokens are spent on
//          the old conversation at all.
//
// Then the conversation is ended and a new one started (`Agent.fresh`), and the
// new one is given the note. A lead is given its brief again first.
//
// Workers are handled by team.ts between tasks, with no note at all: a task is
// complete in itself, and the brain reminds the worker of its last tasks.

export type Record_ = Pick<OutputEntry, "kind" | "text">[];

type Hooks = {
  agents: Map<string, Agent>;
  // The words a lead is given when it becomes one, or null if this agent is not a lead.
  leadBrief: (name: string) => string | null;
  // True while any of a lead's workers is busy or has a request waiting.
  teamBusy: (name: string) => boolean;
  // For a lead: a line for each worker, with what it last did. Empty for others.
  teamLines: (name: string) => string[];
  // Whether the agent's stored conversation is still fresh enough to read cheaply.
  warm: (name: string) => boolean;
  tell: (message: string, agent?: string) => void;
};

const ASK =
  "Your conversation is about to be put away to save tokens, and a new one started in this folder. You will not remember this one. " +
  "Write the note your next conversation will start from. Plain text, at most 300 words: the goal you are working towards; what is finished; what is in progress and exactly where it stands; " +
  "what is waiting on the user; the names of any workers and what each is for; decisions the user made that must not be lost; and anything you would otherwise have to find out again. " +
  "Reply with the note only. Do not start any line with @. Do not use any tool.";

const flat = (text: string, most: number): string => {
  const one = text.replace(/\s+/g, " ").trim();
  return one.length > most ? one.slice(0, most - 3) + "..." : one;
};

// The handoff note for an agent that is not asked for one: put together from
// what its terminal shows. Brain-made prompts (briefs, decisions, reports) are
// left out of "asked", so what remains is what the user wanted.
export function noteFromRecord(record: Record_, teamLines: string[]): string {
  const fromBrain = /^(You are the lead of a team|You are "|\[decide|\[report|\[package|\[system\]|Your conversation is about to be put away|This is a fresh start|A note from)/;
  const asked = record.filter((e) => e.kind === "user" && e.text.trim() && !fromBrain.test(e.text.trim())).slice(-4);
  const said = record.filter((e) => e.kind === "agent" && e.text.trim()).slice(-3);
  const lines: string[] = [];
  lines.push("The last things the user asked of you, the newest last:");
  lines.push(...(asked.length ? asked.map((e) => `- ${flat(e.text, 700)}`) : ["- (nothing is on record)"]));
  lines.push("");
  lines.push("The last things you said, the newest last:");
  lines.push(...(said.length ? said.map((e) => `- ${flat(e.text, 1200)}`) : ["- (nothing is on record)"]));
  if (teamLines.length) {
    lines.push("");
    lines.push("Your workers, and what each last did:");
    lines.push(...teamLines.map((line) => `- ${line}`));
  }
  return lines.join("\n");
}

// Agents that have been asked for their note, and what they have said since.
const waiting = new Map<string, string>();
let hooks: Hooks;

export function startFresh(h: Hooks, taps: ((msg: BrainMessage) => void)[]): void {
  hooks = h;
  const before = new Map<string, string>();
  taps.push((msg) => {
    if (msg.type === "output") {
      if (msg.kind === "agent" && msg.text && waiting.has(msg.agent)) waiting.set(msg.agent, waiting.get(msg.agent)! + msg.text);
      return;
    }
    if (msg.type !== "state") return;
    const was = before.get(msg.agent);
    before.set(msg.agent, msg.state);
    if (!waiting.has(msg.agent) || !(was === "working" || was === "needs_approval")) return;
    if (msg.state === "error" || (msg.state === "idle" && msg.detail === "cancelled")) {
      waiting.delete(msg.agent);
      hooks.tell(`${msg.agent} did not finish its handoff note, so its conversation was left as it is.`, msg.agent);
      return;
    }
    if (msg.state !== "done" && msg.state !== "idle") return;
    const name = msg.agent;
    const note = waiting.get(name)!.trim();
    waiting.delete(name);
    // After the state change has gone out, and after the team has read the turn.
    setTimeout(() => void finish(name, note, true), 50);
  });
}

// Gives an agent a fresh start. A warm agent is asked for its handoff note and
// the rest follows when it has written it; a cold one gets a note made from the
// record, at once. `how` forces one or the other. Gives the reason if it cannot
// be done now.
export function freshStart(name: string, how?: "ask" | "record"): string | null {
  const agent = hooks.agents.get(name);
  if (!agent) return `no agent named ${name}`;
  if (waiting.has(name)) return `${name} is already writing its handoff note`;
  if (agent.state !== "idle" && agent.state !== "done") return `${name} is busy; give it a fresh start when it has finished`;
  if (hooks.teamBusy(name)) return `${name}'s workers are still busy or waiting; give it a fresh start when they have finished`;

  if ((how ?? (hooks.warm(name) ? "ask" : "record")) === "record") {
    const note = noteFromRecord(agent.snapshot().output, hooks.teamLines(name));
    setTimeout(() => void finish(name, note, false), 0);
    return null;
  }
  waiting.set(name, "");
  try {
    agent.prompt(ASK);
  } catch (e) {
    waiting.delete(name);
    return e instanceof Error ? e.message : String(e);
  }
  return null;
}

async function finish(name: string, note: string, itsOwn: boolean): Promise<void> {
  const agent = hooks.agents.get(name);
  if (!agent) return;
  if (itsOwn && note.length < 40) {
    hooks.tell(`${name} wrote no handoff note to speak of, so its conversation was left as it is.`, name);
    return;
  }
  try {
    await agent.fresh(
      itsOwn
        ? "A fresh start: this is a new conversation. The agent does not remember the above; it starts from the handoff note it wrote."
        : "A fresh start: this is a new conversation. The agent does not remember the above. It had been idle so long that asking it for a note would have cost more than everything a fresh start saves, so it starts from a note made from this record.",
    );
  } catch (e) {
    hooks.tell(`${name} could not be given a fresh start: ${e instanceof Error ? e.message : e}`, name);
    return;
  }
  const brief = hooks.leadBrief(name);
  const opening =
    (brief ? brief + "\n\n" : "") +
    "This is a fresh start. Your earlier conversation in this folder was put away to save tokens, and you do not remember it. " +
    (itsOwn
      ? "Before it ended you wrote yourself this handoff note:"
      : "You did not write a handoff note, because you had been idle a long time and asking you would have meant reading that whole conversation again at full price. This note was put together from the record of it instead. It is only what was asked and said last, so check the files and `git log` before relying on it, and ask the user if something you need is missing:") +
    "\n\n" +
    note.slice(0, 6000) +
    "\n\nYour files, your commits and any workers' copies are as you left them. Reply with one short line saying you have the note, and wait for the user.";
  // The new conversation takes a moment to be ready for its first prompt.
  for (let attempt = 0; attempt < 40; attempt++) {
    try {
      agent.prompt(opening);
      return;
    } catch {
      await new Promise((done) => setTimeout(done, 500));
    }
  }
  hooks.tell(`${name} has a new conversation, but could not be given its handoff note. Paste it in yourself:\n\n${note.slice(0, 2000)}`, name);
}
