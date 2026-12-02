import { closeSync, existsSync, openSync, readdirSync, readFileSync, readSync, statSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import { join } from "node:path";
import { KIND_NAMES } from "./kinds.ts";
import type { AgentKind } from "./protocol.ts";

// How many tokens each agent has used. Nothing is estimated: the agent program
// (Claude Code) writes every reply to its own conversation file on this PC,
// with the token counts the service reported for it. This only reads those
// files. It never changes them, and nothing leaves the PC.
//
// A reply's tokens are of four kinds:
//
//   written   what the agent wrote (output)
//   new       what it read for the first time (input, and input stored for reuse)
//   reread    the conversation so far, read again from the cache; this is most
//             of the count in a long conversation, and the cheapest kind
//
// "Context" is how much the agent had in front of it for its last reply: how
// full its memory of the conversation is.
//
// Limits, said in the report too: only replies that reached the conversation
// file are counted; a conversation that was removed takes its counts with it;
// and these are tokens, not money (the agents run on the user's subscription).
//
// The other agent programs (kinds.ts), checked 2026-12-01 with one prompt each:
//
// - Antigravity (agy 1.5.21, kind "gemini") writes every step to
//   ~/.gemini/antigravity-cli/brain/<session id>/.system_generated/logs/transcript.jsonl.
//   A model step ("type": "PLANNER_RESPONSE") carries "model", "created_at",
//   "input_tokens" (not read from the cache), "cache_read_tokens" and
//   "output_tokens" (thinking included). It reports no stored tokens: Gemini's
//   cache costs nothing to fill. The same counts come over ACP too, as "usage"
//   on the session/prompt answer (inputTokens, outputTokens, cachedReadTokens,
//   cachedWriteTokens, thoughtTokens, totalTokens), but the file is kept and
//   says which step and model, so it is what is read.
// - Kiro (3.8.1) reports no tokens at all: not over ACP, not in its files. It
//   reports credits, its plan's own unit, per prompt turn: in
//   ~/.kiro/sessions/<folder>/<session id>/messages.jsonl as
//   {"payload": {"type": "usage_summary", "promptTurnSummaries": [{"unit": "credit", "usage": 0.04}], "requestIds": [...]}},
//   and how full its context is, as a percent ("contextUsage"). Those are
//   counted; its tokens are shown as "not reported", never as 0.

export type Tokens = { written: number; fresh: number; reread: number; replies: number };
// A cold rebuild: a reply for which most of a large conversation had to be
// stored again, because its cache had run out (the agent sat idle too long) or
// was thrown away (a model switch, a compaction). Reading a stored conversation
// is the cheapest thing an agent does; storing it again is among the dearest.
export type Cold = { turns: number; tokens: number };
export type AgentUsage = {
  name: string;
  kind: AgentKind;
  found: boolean;
  // false for a program that does not report tokens (Kiro): its token counts are not 0 but unknown.
  tokens: boolean;
  // Credits, for a program that counts in them (Kiro). Zero for the others.
  credits: { today: number; all: number };
  // How full its context is, in percent, when the program says so instead of a token count (Kiro); -1 otherwise.
  contextPercent: number;
  model: string;
  context: number;
  today: Tokens;
  all: Tokens;
  coldToday: Cold;
  coldAll: Cold;
  // Of today's new tokens: stored for an hour, stored for five minutes, not stored.
  storedHour: number;
  storedMinutes: number;
  unstored: number;
  // When it last replied (milliseconds, 0 if never) and how long its stored conversation lasts.
  lastAt: number;
  keptMinutes: number;
};

// A stored conversation lasts an hour for a main conversation on a subscription,
// five minutes otherwise; each reply starts the time again. Past it, the next
// prompt stores the whole conversation again. `margin` leaves room for the
// reply itself to arrive in time.
export function isWarm(lastAt: number, keptMinutes: number, now = Date.now(), marginMinutes = 6): boolean {
  if (!lastAt) return false;
  return now - lastAt < Math.max(1, keptMinutes - marginMinutes) * 60_000;
}

const COLD_SHARE = 0.5; // of the conversation stored again in one reply
const COLD_SIZE = 60_000; // tokens: smaller conversations are cheap to store anyway

// A conversation this long is worth putting away; a new one starts at about FRESH.
const HEAVY = 120_000;
const FRESH = 45_000;

const none = (): Tokens => ({ written: 0, fresh: 0, reread: 0, replies: 0 });
export const total = (t: Tokens): number => t.written + t.fresh + t.reread;

// `credits` is Kiro's unit; `calls` is how many model calls one Kiro prompt turn made.
type Reply = { written: number; fresh: number; reread: number; day: string; hour: number; at: number; input: number; hourly: number; minutes: number; first: boolean; credits?: number; calls?: number };

// What has been read of one conversation file so far. A file only grows, so
// each look reads just what was added since the last one.
type Seen = { file: string; offset: number; rest: string; replies: Map<string, Reply>; model: string; context: number; lastAt: number; keptMinutes: number; contextPercent: number };
type Note = (state: Seen, line: string) => void;
const seen = new Map<string, Seen>();

function projectsFolder(): string {
  return join(process.env.CLAUDE_CONFIG_DIR || join(homedir(), ".claude"), "projects");
}

// The conversation file of a session: <projects>/<folder name>/<session id>.jsonl.
// The folder's name is made from the agent's folder by the agent program, so it
// is looked for rather than worked out.
export function findConversation(sessionId: string, projects = projectsFolder()): string | null {
  if (!/^[A-Za-z0-9-]{8,64}$/.test(sessionId)) return null;
  let folders: string[];
  try {
    folders = readdirSync(projects);
  } catch {
    return null;
  }
  for (const folder of folders) {
    const file = join(projects, folder, `${sessionId}.jsonl`);
    if (existsSync(file)) return file;
  }
  return null;
}

function dayOf(stamp: unknown): string {
  const when = typeof stamp === "string" ? new Date(stamp) : new Date(NaN);
  if (Number.isNaN(when.getTime())) return "";
  // The user's own day, not UTC's.
  return `${when.getFullYear()}-${String(when.getMonth() + 1).padStart(2, "0")}-${String(when.getDate()).padStart(2, "0")}`;
}

// The hour of the user's own day, 0 to 23 (0 if the stamp cannot be read).
function hourOf(stamp: unknown): number {
  const when = typeof stamp === "string" ? new Date(stamp) : new Date(NaN);
  return Number.isNaN(when.getTime()) ? 0 : when.getHours();
}

const count = (value: unknown): number => (typeof value === "number" && Number.isFinite(value) && value > 0 ? value : 0);

// Takes in one line of a Claude Code conversation file.
function note(state: Seen, line: string): void {
  let entry: { type?: unknown; timestamp?: unknown; message?: { id?: unknown; model?: unknown; usage?: Record<string, unknown> } };
  try {
    entry = JSON.parse(line);
  } catch {
    return; // not a whole line, or not JSON: nothing to count
  }
  const usage = entry?.message?.usage;
  if (entry?.type !== "assistant" || !usage || typeof usage !== "object") return;
  const id = typeof entry.message!.id === "string" ? entry.message!.id : "";
  if (!id) return;
  // How long what was stored is kept: the service says, for each reply.
  const kept = usage.cache_creation && typeof usage.cache_creation === "object" ? (usage.cache_creation as Record<string, unknown>) : {};
  const stored = count(usage.cache_creation_input_tokens);
  const hourly = count(kept.ephemeral_1h_input_tokens);
  const when = typeof entry.timestamp === "string" ? Date.parse(entry.timestamp) : NaN;
  const reply: Reply = {
    written: count(usage.output_tokens),
    fresh: count(usage.input_tokens) + stored,
    reread: count(usage.cache_read_input_tokens),
    day: dayOf(entry.timestamp),
    hour: hourOf(entry.timestamp),
    at: Number.isNaN(when) ? 0 : when,
    input: count(usage.input_tokens),
    hourly,
    minutes: Math.max(0, stored - hourly),
    first: state.replies.size === 0 || state.replies.keys().next().value === id,
  };
  // One reply is written as several lines, each with the reply's counts so far:
  // it is counted once, at its largest.
  const before = state.replies.get(id);
  const size = (r: Reply) => r.written + r.fresh + r.reread;
  if (!before || size(reply) >= size(before)) state.replies.set(id, { ...reply, day: reply.day || before?.day || "" });
  if (typeof entry.message!.model === "string" && !entry.message!.model.startsWith("<")) state.model = entry.message!.model;
  state.context = reply.fresh + reply.reread;
  if (reply.at) state.lastAt = Math.max(state.lastAt, reply.at);
  if (stored > 0) state.keptMinutes = hourly * 2 >= stored ? 60 : 5;
}

// Takes in one line of an Antigravity transcript: a model step has its counts.
function noteAgy(state: Seen, line: string): void {
  let step: { step_index?: unknown; created_at?: unknown; model?: unknown; input_tokens?: unknown; cache_read_tokens?: unknown; output_tokens?: unknown };
  try {
    step = JSON.parse(line);
  } catch {
    return;
  }
  if (!step || typeof step !== "object" || typeof step.step_index !== "number") return;
  if (step.input_tokens === undefined && step.output_tokens === undefined) return;
  const id = `step-${step.step_index}`;
  const when = typeof step.created_at === "string" ? Date.parse(step.created_at) : NaN;
  const reply: Reply = {
    written: count(step.output_tokens),
    fresh: count(step.input_tokens),
    reread: count(step.cache_read_tokens),
    day: dayOf(step.created_at),
    hour: hourOf(step.created_at),
    at: Number.isNaN(when) ? 0 : when,
    input: count(step.input_tokens),
    hourly: 0,
    minutes: 0,
    first: state.replies.size === 0 || state.replies.keys().next().value === id,
  };
  state.replies.set(id, reply);
  if (typeof step.model === "string" && step.model) state.model = step.model;
  state.context = reply.fresh + reply.reread;
  if (reply.at) state.lastAt = Math.max(state.lastAt, reply.at);
}

// Takes in one line of a Kiro session's messages.jsonl: credits per prompt
// turn, and how full the context is. Kiro writes no token counts.
function noteKiro(state: Seen, line: string): void {
  let entry: { id?: unknown; timestamp?: unknown; payload?: { type?: unknown; key?: unknown; value?: { usagePercentage?: unknown }; promptTurnSummaries?: unknown; requestIds?: unknown } };
  try {
    entry = JSON.parse(line);
  } catch {
    return;
  }
  const payload = entry?.payload;
  if (!payload || typeof payload !== "object") return;
  if (payload.type === "session_metadata" && payload.key === "contextUsage") {
    const percent = payload.value?.usagePercentage;
    if (typeof percent === "number" && Number.isFinite(percent)) state.contextPercent = percent;
    return;
  }
  if (payload.type !== "usage_summary" || typeof entry.id !== "string") return;
  const summaries = Array.isArray(payload.promptTurnSummaries) ? (payload.promptTurnSummaries as { unit?: unknown; usage?: unknown }[]) : [];
  const credits = summaries.filter((s) => s && s.unit === "credit").reduce((sum, s) => sum + count(s.usage), 0);
  const when = typeof entry.timestamp === "string" ? Date.parse(entry.timestamp) : NaN;
  // One prompt turn may be several calls to the model; each is a reply, as for the others.
  const calls = Array.isArray(payload.requestIds) ? Math.max(1, payload.requestIds.length) : 1;
  state.replies.set(entry.id, {
    written: 0, fresh: 0, reread: 0, input: 0, hourly: 0, minutes: 0, first: false,
    day: dayOf(entry.timestamp), hour: hourOf(entry.timestamp), at: Number.isNaN(when) ? 0 : when,
    credits, calls,
  });
  if (!Number.isNaN(when)) state.lastAt = Math.max(state.lastAt, when);
}

// True for a reply that stored most of a large conversation again.
function cold(reply: Reply): boolean {
  const size = reply.fresh + reply.reread;
  return !reply.first && size >= COLD_SIZE && reply.hourly + reply.minutes >= COLD_SHARE * size;
}

// Reads what has been added to a conversation file since the last look.
function catchUp(sessionId: string, file: string, noteLine: Note = note): Seen {
  let state = seen.get(sessionId);
  let size = 0;
  try {
    size = statSync(file).size;
  } catch {
    size = 0;
  }
  // A new file, or one that shrank (it was rewritten): start again.
  if (!state || state.file !== file || size < state.offset) {
    state = { file, offset: 0, rest: "", replies: new Map(), model: "", context: 0, lastAt: 0, keptMinutes: 60, contextPercent: -1 };
    seen.set(sessionId, state);
  }
  if (size <= state.offset) return state;
  let handle: number | undefined;
  try {
    handle = openSync(file, "r");
    const chunk = Buffer.alloc(1024 * 1024);
    while (state.offset < size) {
      const read = readSync(handle, chunk, 0, Math.min(chunk.length, size - state.offset), state.offset);
      if (read <= 0) break;
      state.offset += read;
      const text = state.rest + chunk.toString("utf8", 0, read);
      const lines = text.split("\n");
      state.rest = lines.pop() ?? ""; // a line still being written waits for its end
      for (const line of lines) if (line.trim()) noteLine(state, line);
    }
  } catch {
    // Unreadable right now: what was counted before still stands.
  } finally {
    if (handle !== undefined) closeSync(handle);
  }
  return state;
}

const AGY_BRAIN = join(homedir(), ".gemini", "antigravity-cli", "brain");
const KIRO_SESSIONS = join(homedir(), ".kiro", "sessions");

// Antigravity's transcript of a session: <brain>/<session id>/.system_generated/logs/transcript.jsonl.
export function findAgyTranscript(sessionId: string, root = AGY_BRAIN): string | null {
  if (!/^[A-Za-z0-9-]{8,64}$/.test(sessionId)) return null;
  const file = join(root, sessionId, ".system_generated", "logs", "transcript.jsonl");
  return existsSync(file) ? file : null;
}

// Kiro's record of a session: <sessions>/<folder>/<session id>/messages.jsonl,
// where the folder is named by Kiro (from the project folder), so it is looked for.
export function findKiroMessages(sessionId: string, root = KIRO_SESSIONS): string | null {
  if (!/^[A-Za-z0-9_-]{8,80}$/.test(sessionId)) return null;
  let folders: string[];
  try {
    folders = readdirSync(root);
  } catch {
    return null;
  }
  for (const folder of folders) {
    const file = join(root, folder, sessionId, "messages.jsonl");
    if (existsSync(file)) return file;
  }
  return null;
}

// Where each program keeps a session's record, and how to read a line of it.
const READERS: Record<AgentKind, { find: (sessionId: string, root?: string) => string | null; note: Note }> = {
  claude: { find: findConversation, note },
  gemini: { find: findAgyTranscript, note: noteAgy },
  kiro: { find: findKiroMessages, note: noteKiro },
};

// Whether a program reports token counts at all.
export const REPORTS_TOKENS: Record<AgentKind, boolean> = { claude: true, gemini: true, kiro: false };

// `projects` is the folder the program keeps its records in (for tests).
export function agentUsage(name: string, sessionId: string | undefined, today = dayOf(new Date().toISOString()), projects?: string, kind: AgentKind = "claude"): AgentUsage {
  const usage: AgentUsage = {
    name, kind, found: false, tokens: REPORTS_TOKENS[kind], credits: { today: 0, all: 0 }, contextPercent: -1, model: "", context: 0, today: none(), all: none(),
    coldToday: { turns: 0, tokens: 0 }, coldAll: { turns: 0, tokens: 0 }, storedHour: 0, storedMinutes: 0, unstored: 0, lastAt: 0, keptMinutes: 60,
  };
  if (!sessionId) return usage;
  const reader = READERS[kind];
  const key = kind === "claude" ? sessionId : `${kind}:${sessionId}`;
  const known = seen.get(key);
  const file = known && existsSync(known.file) ? known.file : reader.find(sessionId, projects);
  if (!file) return usage;
  const state = catchUp(key, file, reader.note);
  usage.found = true;
  usage.model = state.model;
  usage.context = state.context;
  usage.contextPercent = state.contextPercent;
  usage.lastAt = state.lastAt;
  usage.keptMinutes = state.keptMinutes;
  for (const reply of state.replies.values()) {
    const isToday = reply.day === today;
    usage.credits.all += reply.credits ?? 0;
    if (isToday) usage.credits.today += reply.credits ?? 0;
    if (cold(reply)) {
      for (const tally of isToday ? [usage.coldAll, usage.coldToday] : [usage.coldAll]) {
        tally.turns++;
        tally.tokens += reply.hourly + reply.minutes;
      }
    }
    if (isToday) {
      usage.storedHour += reply.hourly;
      usage.storedMinutes += reply.minutes;
      usage.unstored += reply.input;
    }
    for (const bucket of reply.day === today ? [usage.all, usage.today] : [usage.all]) {
      bucket.written += reply.written;
      bucket.fresh += reply.fresh;
      bucket.reread += reply.reread;
      bucket.replies += reply.calls ?? 1;
    }
  }
  return usage;
}

// 950, 12k, 418k, 1.2M, 34M.
export function short(tokens: number): string {
  if (tokens < 1000) return String(Math.round(tokens));
  if (tokens < 999_500) return `${Math.round(tokens / 1000)}k`;
  if (tokens < 9_950_000) return `${(tokens / 1_000_000).toFixed(1)}M`;
  return `${Math.round(tokens / 1_000_000)}M`;
}

// "claude-fable-5-2" reads better as "fable 5.2".
function modelName(model: string): string {
  const match = /^claude-([a-z]+)-(\d+)-(\d+)/.exec(model);
  return match ? `${match[1]} ${match[2]}.${match[3]}` : model;
}

// 0.017, 0.43, 12.5 credits.
export function credits(n: number): string {
  return n < 1 ? n.toFixed(3) : n < 100 ? n.toFixed(2) : String(Math.round(n));
}

// Objects made before kinds existed count as Claude Code, which reports tokens.
const kindOf = (a: AgentUsage): AgentKind => a.kind ?? "claude";
const reportsTokens = (a: AgentUsage): boolean => a.tokens !== false;

function parts(t: Tokens): string {
  return `${short(total(t))} (written ${short(t.written)}, new ${short(t.fresh)}, reread ${short(t.reread)})`;
}

// The report viewers show: totals first, then each team, then every agent,
// the heaviest today first.
export function usageText(agents: AgentUsage[], teams: { lead: string; workers: string[] }[], now = Date.now()): string {
  const sum = (list: AgentUsage[], which: "today" | "all"): Tokens =>
    list.reduce((acc, a) => ({ written: acc.written + a[which].written, fresh: acc.fresh + a[which].fresh, reread: acc.reread + a[which].reread, replies: acc.replies + a[which].replies }), none());
  const lines: string[] = [];
  // A program that reports no tokens (Kiro) is left out of the token totals, not counted as 0.
  const counted = agents.filter(reportsTokens);
  const uncounted = agents.filter((a) => !reportsTokens(a));
  const today = sum(counted, "today");
  const all = sum(counted, "all");
  lines.push(`Today: ${parts(today)} in ${today.replies} replies.`);
  lines.push(`All time, these agents: ${parts(all)} in ${all.replies} replies.`);
  if (uncounted.length > 0) lines.push(`Not in these totals: ${uncounted.map((a) => `${a.name} (${KIND_NAMES[kindOf(a)]})`).join(", ")}. Tokens not reported: that program reports credits instead.`);
  // What the count hides. A reread token is the cheapest there is (at list price about 1/200 of a written
  // one on the newest models); a stored one costs 50 to 80 times a reread, and a written one the most.
  const add = (pick: (a: AgentUsage) => number) => agents.reduce((sum, a) => sum + pick(a), 0);
  lines.push(`Of today's new tokens: ${short(add((a) => a.storedHour))} stored for an hour, ${short(add((a) => a.storedMinutes))} stored for five minutes, ${short(add((a) => a.unstored))} not stored.`);
  const coldTurns = add((a) => a.coldToday.turns);
  lines.push(
    coldTurns > 0
      ? `Cold rebuilds today: ${coldTurns} replies stored ${short(add((a) => a.coldToday.tokens))} tokens again. These are the dear ones: a long conversation prompted after its stored copy ran out is stored again in full.`
      : "Cold rebuilds today: none. (A long conversation prompted after its stored copy has run out is stored again in full; that is the dear kind of reply.)",
  );
  lines.push("");

  const byName = new Map(agents.map((a) => [a.name, a]));
  const inTeams = teams.filter((team) => byName.has(team.lead) && team.workers.some((w) => byName.has(w)));
  if (inTeams.length > 0) {
    lines.push("TEAMS (the lead and its workers together)");
    for (const team of inTeams) {
      const members = [team.lead, ...team.workers].map((n) => byName.get(n)).filter((a): a is AgentUsage => !!a);
      lines.push(`  ${team.lead}'s team: today ${short(total(sum(members, "today")))}, all time ${short(total(sum(members, "all")))}, ${members.length} agents`);
    }
    lines.push("");
  }

  // Side by side, one line per program, when more than Claude Code is running.
  const kinds = [...new Set(agents.map(kindOf))];
  if (kinds.some((k) => k !== "claude")) {
    lines.push("BY PROGRAM (side by side)");
    for (const kind of (["claude", "gemini", "kiro"] as AgentKind[]).filter((k) => kinds.includes(k))) {
      const mine = agents.filter((a) => kindOf(a) === kind);
      const n = `${mine.length} agent${mine.length === 1 ? "" : "s"}`;
      if (!mine.some(reportsTokens)) {
        const c = (which: "today" | "all") => mine.reduce((x, a) => x + (a.credits?.[which] ?? 0), 0);
        const r = (which: "today" | "all") => mine.reduce((x, a) => x + a[which].replies, 0);
        lines.push(`  ${KIND_NAMES[kind]}, ${n}: tokens not reported; today ${credits(c("today"))} credits in ${r("today")} replies, all time ${credits(c("all"))} credits in ${r("all")} replies`);
        continue;
      }
      const t = sum(mine, "today");
      const a = sum(mine, "all");
      lines.push(`  ${KIND_NAMES[kind]}, ${n}: today ${parts(t)} in ${t.replies} replies; all time ${short(total(a))} in ${a.replies} replies`);
    }
    lines.push("");
  }

  lines.push("AGENTS (heaviest today first)");
  const ordered = [...agents].sort((a, b) => total(b.today) - total(a.today) || total(b.all) - total(a.all) || a.name.localeCompare(b.name));
  for (const a of ordered) {
    if (!a.found) {
      lines.push(`  ${a.name}: nothing counted yet (it has not replied, or its conversation file was not found)`);
      continue;
    }
    const label = kindOf(a) === "claude" ? a.name : `${a.name} (${KIND_NAMES[kindOf(a)]})`;
    if (!reportsTokens(a)) {
      lines.push(`  ${label}: tokens not reported; today ${credits(a.credits.today)} credits in ${a.today.replies} replies`);
      lines.push(`      all time ${credits(a.credits.all)} credits in ${a.all.replies} replies${a.contextPercent >= 0 ? `; context ${a.contextPercent < 10 ? a.contextPercent.toFixed(1) : Math.round(a.contextPercent)}% full` : ""}`);
      continue;
    }
    lines.push(`  ${label}: today ${parts(a.today)}, ${a.today.replies} replies`);
    lines.push(`      all time ${short(total(a.all))} in ${a.all.replies} replies; context now ${short(a.context)}${a.model ? "; " + modelName(a.model) : ""}`);
    // A long conversation is reread whole at every step. Say so where it is costing the most.
    if (a.context >= HEAVY) lines.push(`      every step rereads ${short(a.context)}: a fresh start would bring that to about ${short(FRESH)}`);
    if (a.coldAll.turns > 0) lines.push(`      cold rebuilds: ${a.coldToday.turns} today (${short(a.coldToday.tokens)} stored again), ${a.coldAll.turns} in all (${short(a.coldAll.tokens)})`);
    // How long a stored conversation lasts is known for Claude Code only.
    if (kindOf(a) === "claude" && a.context >= COLD_SIZE && a.lastAt && !isWarm(a.lastAt, a.keptMinutes, now, 0)) lines.push(`      its stored conversation has run out: the next prompt stores ${short(a.context)} again. A fresh start now costs nothing extra.`);
  }
  lines.push("");
  lines.push("Written is what an agent wrote. New is what it read for the first time. Reread is the conversation so far, read again from the cache: the largest number and the cheapest kind.");
  lines.push("Counted from each agent's own conversation file on this PC. These are tokens, not money. A conversation that was removed is no longer counted.");
  if (kinds.some((k) => k !== "claude")) lines.push("A reply is one call to the model. Gemini (Antigravity) reports no stored tokens: its new tokens are all input read for the first time. Kiro reports credits, its plan's unit, and no tokens.");
  return lines.join("\n");
}

// ---- over time ----
//
// Usage by day covers more than the agents running now: every conversation the
// agent program has kept for this project's folders. That is the agents of
// today, agents that were removed, and Claude Code sessions run by hand in the
// project folder ("at the desk"). The agent program deletes old conversation
// files after a while, so each day's totals are also written to a small ledger
// (usage.json in the brain's folder) and stay there when the files are gone.

export type DayUsage = { day: string; written: number; fresh: number; reread: number; replies: number; who: Record<string, number> };
export type History = { today: string; days: DayUsage[]; hours: number[] };
type Ledger = { sessions: Record<string, { who: string; days: Record<string, [number, number, number, number]> }> };

// The name the agent program gives the folder that holds a folder's conversations.
export function conversationFolder(path: string): string {
  return path.replace(/[^A-Za-z0-9]/g, "-");
}

const DESK = "at the desk";
let ledger: Ledger | null = null;
let ledgerSaved = "";

function loadLedger(file: string): Ledger {
  try {
    const parsed = JSON.parse(readFileSync(file, "utf8"));
    if (parsed && typeof parsed.sessions === "object" && parsed.sessions) return parsed as Ledger;
  } catch {
    // None yet, or unreadable: start one.
  }
  return { sessions: {} };
}

export type HistoryOptions = {
  // The agents running now: whose conversation is whose, and the folders they work in or came from.
  // `kind` left out is Claude Code. Other programs' agents are counted from their own records
  // while they run (Kiro's not at all: it reports no tokens).
  agents: { name: string; sessionId: string | undefined; folders: string[]; kind?: AgentKind }[];
  // The folder workers' copies live in (<brain folder>/work), and other folders of the brain's own agents.
  workFolder: string;
  ownFolders: string[];
  // Folders whose conversations go by a name of their own (the gatekeeper's).
  named?: Record<string, string>;
  ledgerFile: string | null;
  days?: number;
  today?: string;
  projects?: string;
  agyRoot?: string;
};

export function usageHistory(options: HistoryOptions): History {
  const projects = options.projects ?? projectsFolder();
  const today = options.today ?? dayOf(new Date().toISOString());
  if (!ledger || options.ledgerFile === null) ledger = options.ledgerFile ? loadLedger(options.ledgerFile) : { sessions: {} };
  const book = ledger;

  const nameOf = new Map<string, string>();
  for (const agent of options.agents) if (agent.sessionId && (agent.kind ?? "claude") === "claude") nameOf.set(agent.sessionId, agent.name);
  const workPrefix = conversationFolder(options.workFolder) + "-";
  const named = new Map(Object.entries(options.named ?? {}).map(([folder, name]) => [conversationFolder(folder), name]));
  const wanted = new Set<string>([...options.agents.flatMap((a) => a.folders), ...options.ownFolders].map(conversationFolder).concat([...named.keys()]));
  let folders: string[] = [];
  try {
    folders = readdirSync(projects).filter((folder) => wanted.has(folder) || folder.startsWith(workPrefix));
  } catch {
    folders = [];
  }

  const hours = new Array<number>(24).fill(0);
  for (const folder of folders) {
    let files: string[] = [];
    try {
      files = readdirSync(join(projects, folder)).filter((f) => f.endsWith(".jsonl"));
    } catch {
      continue;
    }
    for (const name of files) {
      const sessionId = name.slice(0, -".jsonl".length);
      const state = catchUp(sessionId, join(projects, folder, name));
      if (state.replies.size === 0) continue;
      // A conversation an agent has since left (after a fresh start) stays under that agent's name.
      const known = book.sessions[sessionId]?.who;
      const who = nameOf.get(sessionId) ?? named.get(folder) ?? (known && known !== DESK ? known : folder.startsWith(workPrefix) ? `${folder.slice(workPrefix.length)} (earlier)` : DESK);
      const days: Record<string, [number, number, number, number]> = {};
      for (const reply of state.replies.values()) {
        if (!reply.day) continue;
        const sum = (days[reply.day] ??= [0, 0, 0, 0]);
        sum[0] += reply.written;
        sum[1] += reply.fresh;
        sum[2] += reply.reread;
        sum[3]++;
        if (reply.day === today) hours[reply.hour] = (hours[reply.hour] ?? 0) + reply.written + reply.fresh + reply.reread;
      }
      book.sessions[sessionId] = { who, days };
    }
  }

  // Antigravity agents running now: their transcripts are kept per session, not per folder.
  for (const agent of options.agents) {
    if (agent.kind !== "gemini" || !agent.sessionId) continue;
    const file = findAgyTranscript(agent.sessionId, options.agyRoot);
    if (!file) continue;
    const state = catchUp(`gemini:${agent.sessionId}`, file, noteAgy);
    const days: Record<string, [number, number, number, number]> = {};
    for (const reply of state.replies.values()) {
      if (!reply.day) continue;
      const sum = (days[reply.day] ??= [0, 0, 0, 0]);
      sum[0] += reply.written;
      sum[1] += reply.fresh;
      sum[2] += reply.reread;
      sum[3]++;
      if (reply.day === today) hours[reply.hour] = (hours[reply.hour] ?? 0) + reply.written + reply.fresh + reply.reread;
    }
    if (Object.keys(days).length) book.sessions[`gemini:${agent.sessionId}`] = { who: agent.name, days };
  }

  if (options.ledgerFile) {
    const text = JSON.stringify(book);
    if (text !== ledgerSaved) {
      try {
        writeFileSync(options.ledgerFile, text, { mode: 0o600 });
        ledgerSaved = text;
      } catch {
        // Not saved this time; it is worked out again from the files next time.
      }
    }
  }

  // The last so-many days, every day present, oldest first.
  const count = options.days ?? 14;
  const byDay = new Map<string, DayUsage>();
  const start = new Date(`${today}T12:00:00`);
  for (let back = count - 1; back >= 0; back--) {
    const day = dayOf(new Date(start.getTime() - back * 86_400_000).toISOString());
    byDay.set(day, { day, written: 0, fresh: 0, reread: 0, replies: 0, who: {} });
  }
  for (const session of Object.values(book.sessions)) {
    for (const [day, sum] of Object.entries(session.days)) {
      const into = byDay.get(day);
      if (!into) continue;
      into.written += sum[0];
      into.fresh += sum[1];
      into.reread += sum[2];
      into.replies += sum[3];
      into.who[session.who] = (into.who[session.who] ?? 0) + sum[0] + sum[1] + sum[2];
    }
  }
  return { today, days: [...byDay.values()], hours };
}

const WEEKDAYS = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

// The days as plain lines, for viewers that show text: a bar of # for each day.
export function historyText(history: History): string {
  const used = history.days.filter((d) => d.replies > 0);
  if (used.length === 0) return "BY DAY\n  Nothing counted yet.";
  const first = history.days.findIndex((d) => d.replies > 0);
  const shown = history.days.slice(first);
  const most = Math.max(...shown.map((d) => d.written + d.fresh + d.reread));
  const lines = ["BY DAY (every conversation kept for this project's folders: agents now and earlier, and Claude Code at the desk)"];
  for (const d of shown) {
    const sum = d.written + d.fresh + d.reread;
    const when = new Date(`${d.day}T12:00:00`);
    const bar = "#".repeat(sum > 0 ? Math.max(1, Math.round((30 * sum) / most)) : 0);
    const top = Object.entries(d.who).sort((a, b) => b[1] - a[1]).slice(0, 3).map(([who, n]) => `${who} ${short(n)}`).join(", ");
    lines.push(`  ${WEEKDAYS[when.getDay()]} ${d.day.slice(5)}  ${short(sum).padStart(5)}  ${bar}${d.day === history.today ? "  (today)" : ""}`);
    if (top) lines.push(`             most: ${top}`);
  }
  return lines.join("\n");
}
