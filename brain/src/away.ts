import type { AgentSnapshot, BrainMessage, PackageInfo } from "./protocol.ts";

// "While you were out": what changed since the user last looked.
//
// The headset comes off for a break, the dashboard's tab sits in the
// background. When the user is back, a viewer asks for a report of kind "away"
// with how many seconds they were gone, and shows the answer before anything
// else: what needs them, what went wrong, what finished, what is still running.
//
// The brain keeps a short list of the moments worth telling (a turn finished,
// a turn failed, a package arrived or was merged). What needs the user and what
// is running is read from the agents as they are now. Nothing is written to
// disk: after a restart the list starts empty, and so do the agents' turns.

export type Moment = {
  ts: number;
  agent: string;
  kind: "finished" | "failed" | "package" | "merged";
  asked: string; // what the agent had been asked, one line
  text: string; // how it ended, one line
};

// One row of the report. `section` says which group it belongs to; `at` is
// when it happened (for "working": when the turn started; 0: not known).
export type AwayRow = {
  section: "needs" | "failed" | "finished" | "working";
  agent: string;
  title: string;
  detail: string;
  at: number;
};

const MAX_MOMENTS = 400;
const MAX_AWAY_SECONDS = 7 * 24 * 3600;
// The guide starts agents and changes nothing; its chatter is not news.
const QUIET = new Set(["guide"]);

export function oneLine(text: string, max: number): string {
  const flat = text.replace(/\s+/g, " ").trim();
  return flat.length > max ? flat.slice(0, max - 3) + "..." : flat;
}

// How an agent's last turn ended, in its own words: the first lines of its
// last message are usually the answer.
function lastWords(snapshot: AgentSnapshot | undefined): { asked: string; said: string } {
  let asked = "";
  let said = "";
  for (const entry of snapshot?.output ?? []) {
    if (entry.kind === "user") {
      asked = entry.text;
      said = "";
    } else if (entry.kind === "agent" && entry.text.trim()) {
      said = entry.text;
    }
  }
  // Lines that are orders to the brain ("@task ...") say nothing to the user.
  const plain = said
    .split("\n")
    .filter((line) => !line.trim().startsWith("@"))
    .join(" ");
  return { asked: oneLine(asked, 110), said: oneLine(plain.replace(/[*_`#]/g, ""), 150) };
}

export class Journal {
  #moments: Moment[] = [];
  #state = new Map<string, string>(); // agent -> its state when last heard from
  #turnStart = new Map<string, number>(); // agent -> when its current turn began
  #packages = new Map<string, string>(); // package id -> its state when last seen
  #look: (name: string) => AgentSnapshot | undefined;
  #now: () => number;

  constructor(look: (name: string) => AgentSnapshot | undefined, now: () => number = Date.now) {
    this.#look = look;
    this.#now = now;
  }

  get moments(): readonly Moment[] {
    return this.#moments;
  }

  #add(moment: Moment): void {
    this.#moments.push(moment);
    if (this.#moments.length > MAX_MOMENTS) this.#moments.splice(0, this.#moments.length - MAX_MOMENTS);
  }

  // Sees everything the brain tells its viewers.
  note(msg: BrainMessage): void {
    if (msg.type === "state") {
      const before = this.#state.get(msg.agent);
      this.#state.set(msg.agent, msg.state);
      const wasBusy = before === "working" || before === "needs_approval";
      if (msg.state === "working" && !wasBusy) this.#turnStart.set(msg.agent, this.#now());
      if (!wasBusy) return; // only the end of a turn is news
      if (msg.state === "done") {
        const words = lastWords(this.#look(msg.agent));
        this.#add({ ts: this.#now(), agent: msg.agent, kind: "finished", asked: words.asked, text: words.said });
      } else if (msg.state === "error") {
        const words = lastWords(this.#look(msg.agent));
        this.#add({ ts: this.#now(), agent: msg.agent, kind: "failed", asked: words.asked, text: oneLine(msg.detail ?? "it stopped with an error", 150) });
      }
      return;
    }
    if (msg.type === "package") {
      const pack = msg.package;
      const before = this.#packages.get(pack.id);
      if (before === pack.state) return;
      this.#packages.set(pack.id, pack.state);
      const notes = oneLine(pack.notes, 150);
      if (pack.state === "waiting") this.#add({ ts: this.#now(), agent: pack.lead, kind: "package", asked: "", text: notes });
      else if (pack.state === "done") this.#add({ ts: this.#now(), agent: pack.lead, kind: "merged", asked: "", text: notes });
      else if (pack.state === "failed") this.#add({ ts: this.#now(), agent: pack.lead, kind: "failed", asked: "the package", text: oneLine(pack.result || "the package did not go through", 150) });
    }
  }

  // The rows to show someone who was gone for `awaySeconds`.
  rows(agents: AgentSnapshot[], packs: PackageInfo | PackageInfo[] | null, awaySeconds: number): AwayRow[] {
    const now = this.#now();
    const since = now - Math.min(Math.max(0, awaySeconds), MAX_AWAY_SECONDS) * 1000;
    const rows: AwayRow[] = [];
    const placed = new Set<string>();

    // 1. Needs the user, as things stand now, however long it has waited.
    for (const pack of Array.isArray(packs) ? packs : packs ? [packs] : []) {
      if (pack.state !== "waiting") continue;
      const count = pack.merges.length;
      rows.push({ section: "needs", agent: pack.lead, title: "A package to review", detail: `${count} worker${count === 1 ? "" : "s"}' work to merge. ${oneLine(pack.notes, 110)}`, at: this.#last(pack.lead, "package") ?? now });
      placed.add(pack.lead);
    }
    for (const agent of agents) {
      if (!agent.approvals.length) continue;
      const more = agent.approvals.length > 1 ? `  (+${agent.approvals.length - 1} more)` : "";
      rows.push({ section: "needs", agent: agent.name, title: "Asks to: " + oneLine(agent.approvals[0]!.title, 80) + more, detail: lastWords(agent).asked, at: 0 });
      placed.add(agent.name);
    }

    // 2. Went wrong: in an error state now, or failed while the user was gone.
    for (const agent of agents) {
      if (placed.has(agent.name) || agent.state !== "error") continue;
      rows.push({ section: "failed", agent: agent.name, title: oneLine(agent.detail ?? "It stopped with an error", 90), detail: lastWords(agent).asked, at: this.#last(agent.name, "failed") ?? now });
      placed.add(agent.name);
    }
    const names = new Set(agents.map((a) => a.name));
    for (const moment of this.#moments) {
      if (moment.ts < since || moment.kind !== "failed" || placed.has(moment.agent)) continue;
      // An agent that failed and has since finished a turn is past it.
      const later = this.#moments.some((m) => m.agent === moment.agent && m.ts > moment.ts && m.kind === "finished");
      if (later) continue;
      rows.push({ section: "failed", agent: moment.agent, title: moment.text, detail: moment.asked, at: moment.ts });
      placed.add(moment.agent);
    }

    // 3. Finished while the user was gone: the latest turn of each agent, and merged packages.
    const finished: AwayRow[] = [];
    for (let i = this.#moments.length - 1; i >= 0; i--) {
      const moment = this.#moments[i]!;
      if (moment.ts < since) break;
      if (moment.kind === "merged") {
        finished.push({ section: "finished", agent: moment.agent, title: "Package merged into the main code", detail: moment.text, at: moment.ts });
        continue;
      }
      if (moment.kind !== "finished" || placed.has(moment.agent) || QUIET.has(moment.agent)) continue;
      // An agent removed since (a worker whose task is done) still finished its work.
      const busy = names.has(moment.agent) && this.#state.get(moment.agent) === "working";
      if (busy) continue; // it is on its next turn; shown as still working
      const turns = this.#moments.filter((m) => m.agent === moment.agent && m.kind === "finished" && m.ts >= since).length;
      finished.push({ section: "finished", agent: moment.agent, title: moment.text || "Finished its turn", detail: (turns > 1 ? `${turns} turns. Last asked: ` : "Asked: ") + (moment.asked || "nothing"), at: moment.ts });
      placed.add(moment.agent);
    }
    rows.push(...finished);

    // 4. Still running.
    for (const agent of agents) {
      if (placed.has(agent.name) || agent.state !== "working") continue;
      const turns = this.#moments.filter((m) => m.agent === agent.name && m.kind === "finished" && m.ts >= since).length;
      const words = lastWords(agent);
      rows.push({ section: "working", agent: agent.name, title: words.asked || agent.detail || "Working", detail: turns > 0 ? `Finished ${turns} turn${turns === 1 ? "" : "s"} while you were out, now on the next.` : agent.detail ?? "", at: this.#turnStart.get(agent.name) ?? now });
    }
    return rows;
  }

  #last(agent: string, kind: Moment["kind"]): number | null {
    for (let i = this.#moments.length - 1; i >= 0; i--) if (this.#moments[i]!.agent === agent && this.#moments[i]!.kind === kind) return this.#moments[i]!.ts;
    return null;
  }
}

export function ago(ms: number): string {
  const seconds = Math.max(0, Math.round(ms / 1000));
  if (seconds < 60) return "just now";
  const minutes = Math.round(seconds / 60);
  if (minutes < 60) return `${minutes} min`;
  const hours = Math.floor(minutes / 60);
  if (hours < 24) return `${hours} h ${minutes % 60} min`;
  return `${Math.floor(hours / 24)} d ${hours % 24} h`;
}

// The report as text, one row per line, for viewers:
//   section <TAB> agent <TAB> title <TAB> detail <TAB> how long ago
// The first line is the summary: "away", "", how long, counts as a sentence.
export function awayText(rows: AwayRow[], awaySeconds: number, now: number): string {
  const count = (section: AwayRow["section"]) => rows.filter((r) => r.section === section).length;
  const parts: string[] = [];
  const needs = count("needs"), failed = count("failed"), finished = count("finished"), working = count("working");
  if (needs) parts.push(`${needs} need${needs === 1 ? "s" : ""} you`);
  if (failed) parts.push(`${failed} went wrong`);
  if (finished) parts.push(`${finished} finished`);
  if (working) parts.push(`${working} still working`);
  const clean = (s: string) => s.replace(/[\t\r\n]+/g, " ");
  const lines = [["away", "", ago(awaySeconds * 1000), parts.length ? parts.join(", ") : "Nothing changed", ""].join("\t")];
  for (const row of rows) lines.push([row.section, clean(row.agent), clean(row.title), clean(row.detail), row.at ? ago(now - row.at) : ""].join("\t"));
  return lines.join("\n");
}

let journal: Journal | null = null;

// Starts keeping the list. `look` gives an agent's current snapshot by name.
export function startAway(look: (name: string) => AgentSnapshot | undefined, taps: ((msg: BrainMessage) => void)[]): Journal {
  const started = new Journal(look);
  journal = started;
  taps.push((msg) => {
    try {
      started.note(msg);
    } catch {
      // The report is a convenience; it must never get in the way of a message.
    }
  });
  return started;
}

export function awayReport(agents: AgentSnapshot[], packs: PackageInfo[], awaySeconds: unknown): { kind: string; title: string; text: string } {
  const seconds = typeof awaySeconds === "number" && Number.isFinite(awaySeconds) && awaySeconds > 0 ? Math.min(awaySeconds, MAX_AWAY_SECONDS) : 30 * 60;
  const now = Date.now();
  const rows = journal ? journal.rows(agents, packs, seconds) : [];
  return { kind: "away", title: "While you were out", text: awayText(rows, seconds, now) };
}
