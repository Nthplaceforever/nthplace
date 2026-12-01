import { spawn } from "node:child_process";
import { closeSync, existsSync, mkdirSync, openSync, readdirSync, readFileSync, readSync, statSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { homedir } from "node:os";
import { dirname, join } from "node:path";
import { Readable, Writable } from "node:stream";
import { fileURLToPath } from "node:url";
import { client, methods, ndJsonStream, PROTOCOL_VERSION } from "@agentclientprotocol/sdk";
import { DIR } from "./store.ts";

// The plan's own meter, read and written down beside what was used.
//
// Nobody outside Anthropic knows how a subscription weighs the different kinds
// of token (written, stored, reread). The meter that matters is the plan's: the
// agent program reports it for the asking ("/usage"), as whole percents of the
// week's limits, without a model call. One reading says little, because a
// percent is millions of tokens. But a reading every hour, kept beside the
// running totals of every kind of token used on this PC, lets the weights be
// worked out from the user's own numbers after a few days.
//
// This runs as its own short program, started by the brain (`startMeter`),
// because it reads every conversation file on the PC and that must never hold
// up the brain:
//
//   node src/meter.ts          take one reading and add it to <brain folder>/meter.json
//
// It costs no tokens: it starts the agent program, opens a session in a folder
// of its own, sends "/usage", reads the answer, and stops it.

export type Totals = { written: number; input: number; storedHour: number; storedMinutes: number; reread: number; replies: number };
export type Reading = {
  at: string; // when, ISO
  week: number | null; // percent of the week's limit used, all models
  fable: number | null; // percent of the week's limit for the top model
  resets: string; // as the meter says it
  // Everything counted on this PC so far, by model family. The difference between two readings is what was used between them.
  totals: Record<string, Totals>;
};

const FILE = join(DIR, "meter.json");
const STATE = join(DIR, "meter-state.json");
const MOST_READINGS = 24 * 60; // about two months of hourly readings

// "claude-fable-5-2" -> "fable"; anything unknown is kept apart as "other".
export function family(model: string): string {
  const match = /^claude-([a-z]+)/.exec(model);
  return match ? match[1]! : "other";
}

// The two limits and when they reset, from the meter's own words.
export function parseMeter(text: string): { week: number | null; fable: number | null; resets: string } {
  const percent = (label: RegExp): number | null => {
    const match = label.exec(text);
    return match ? Number(match[1]) : null;
  };
  const resets = /Resets ([^\n`*]+)/.exec(text);
  return {
    week: percent(/Weekly[^\n]*all models[^\n]*?(\d+(?:\.\d+)?)%/i),
    fable: percent(/Weekly[^\n]*Fable[^\n]*?(\d+(?:\.\d+)?)%/i),
    resets: resets ? resets[1]!.trim() : "",
  };
}

// Asks the agent program for the plan's meter. No model is called.
async function askMeter(): Promise<string> {
  const require = createRequire(import.meta.url);
  const pkg = require.resolve("@agentclientprotocol/claude-agent-acp/package.json");
  const cwd = join(DIR, "meter");
  mkdirSync(cwd, { recursive: true });
  const child = spawn(process.execPath, [join(dirname(pkg), "dist", "index.js")], { cwd, stdio: ["pipe", "pipe", "ignore"] });
  try {
    const stream = ndJsonStream(Writable.toWeb(child.stdin!) as WritableStream<Uint8Array>, Readable.toWeb(child.stdout!) as ReadableStream<Uint8Array>);
    // It has no reason to ask for anything; if it does, the answer is no.
    const app = client({ name: "nthplace-meter" }).onRequest(methods.client.session.requestPermission, async () => ({ outcome: { outcome: "cancelled" } }));
    const conn = app.connect(stream);
    await conn.agent.request(methods.agent.initialize, { protocolVersion: PROTOCOL_VERSION, clientCapabilities: {}, clientInfo: { name: "nthplace-meter", version: "0.0.0" } });
    const session = await conn.agent.buildSession({ cwd, mcpServers: [] }).start();
    let text = "";
    void session.prompt("/usage").catch(() => {});
    for (;;) {
      const msg = await session.nextUpdate();
      if (msg.kind === "stop") break;
      const update = msg.update;
      if (update.sessionUpdate === "agent_message_chunk" && update.content.type === "text") text += update.content.text;
    }
    return text;
  } finally {
    child.kill();
  }
}

// ---- what was used: every conversation file on this PC, read a little further each time ----

type FileState = { offset: number; rest: string; replies: Record<string, [string, number, number, number, number, number]> };
type State = { files: Record<string, FileState> };

const count = (value: unknown): number => (typeof value === "number" && Number.isFinite(value) && value > 0 ? value : 0);

function note(state: FileState, line: string): void {
  let entry: { type?: unknown; message?: { id?: unknown; model?: unknown; usage?: Record<string, unknown> } };
  try {
    entry = JSON.parse(line);
  } catch {
    return;
  }
  const usage = entry?.message?.usage;
  const id = entry?.message?.id;
  if (entry?.type !== "assistant" || !usage || typeof usage !== "object" || typeof id !== "string") return;
  const model = typeof entry.message!.model === "string" ? entry.message!.model : "";
  if (model.startsWith("<")) return; // not a real reply
  const kept = usage.cache_creation && typeof usage.cache_creation === "object" ? (usage.cache_creation as Record<string, unknown>) : {};
  const stored = count(usage.cache_creation_input_tokens);
  const hourly = Math.min(stored, count(kept.ephemeral_1h_input_tokens));
  const now: [string, number, number, number, number, number] = [family(model), count(usage.output_tokens), count(usage.input_tokens), hourly, stored - hourly, count(usage.cache_read_input_tokens)];
  // A reply is written as several lines with its counts so far: it is counted once, at its largest.
  const before = state.replies[id];
  const size = (r: [string, number, number, number, number, number]) => r[1] + r[2] + r[3] + r[4] + r[5];
  if (!before || size(now) >= size(before)) state.replies[id] = now;
}

export function countEverything(projects: string, state: State): Record<string, Totals> {
  let folders: string[] = [];
  try {
    folders = readdirSync(projects);
  } catch {
    folders = [];
  }
  const chunk = Buffer.alloc(4 * 1024 * 1024);
  for (const folder of folders) {
    let names: string[] = [];
    try {
      names = readdirSync(join(projects, folder)).filter((n) => n.endsWith(".jsonl"));
    } catch {
      continue;
    }
    for (const name of names) {
      const file = join(projects, folder, name);
      let size = 0;
      try {
        size = statSync(file).size;
      } catch {
        continue;
      }
      let seen = state.files[file];
      if (!seen || size < seen.offset) seen = state.files[file] = { offset: 0, rest: "", replies: {} };
      if (size <= seen.offset) continue;
      let handle: number | undefined;
      try {
        handle = openSync(file, "r");
        while (seen.offset < size) {
          const read = readSync(handle, chunk, 0, Math.min(chunk.length, size - seen.offset), seen.offset);
          if (read <= 0) break;
          seen.offset += read;
          const lines = (seen.rest + chunk.toString("utf8", 0, read)).split("\n");
          seen.rest = lines.pop() ?? "";
          for (const line of lines) if (line.includes('"usage"')) note(seen, line);
        }
      } catch {
        // Unreadable now: counted next time.
      } finally {
        if (handle !== undefined) closeSync(handle);
      }
    }
  }
  const totals: Record<string, Totals> = {};
  for (const seen of Object.values(state.files)) {
    for (const [fam, written, input, hour, minutes, reread] of Object.values(seen.replies)) {
      const t = (totals[fam] ??= { written: 0, input: 0, storedHour: 0, storedMinutes: 0, reread: 0, replies: 0 });
      t.written += written;
      t.input += input;
      t.storedHour += hour;
      t.storedMinutes += minutes;
      t.reread += reread;
      t.replies++;
    }
  }
  return totals;
}

export function readings(file = FILE): Reading[] {
  try {
    const parsed = JSON.parse(readFileSync(file, "utf8"));
    return Array.isArray(parsed) ? parsed : [];
  } catch {
    return [];
  }
}

const short = (n: number): string => (n < 1000 ? String(Math.round(n)) : n < 999_500 ? `${Math.round(n / 1000)}k` : n < 9_950_000 ? `${(n / 1_000_000).toFixed(1)}M` : `${Math.round(n / 1_000_000)}M`);

// What the readings say so far, for the usage report: where the meter stands,
// and what each percent it has moved has gone with.
export function meterText(list: Reading[], now = Date.now()): string {
  const good = list.filter((r) => r.week !== null);
  const last = good.at(-1);
  if (!last) return "THE PLAN'S METER\n  No reading yet. The brain takes one an hour; it costs no tokens.";
  const lines = ["THE PLAN'S METER (read from the agent program every hour; it costs no tokens)"];
  const age = Math.max(0, Math.round((now - Date.parse(last.at)) / 60_000));
  lines.push(`  This week, all models: ${last.week}% used.${last.fable !== null ? ` The top model's own limit: ${last.fable}% used.` : ""} Resets ${last.resets || "(not said)"}. Read ${age < 90 ? age + " min" : Math.round(age / 60) + " h"} ago.`);
  // Since the oldest reading of this same week (the meter only goes down at a reset).
  let first = last;
  for (let i = good.length - 1; i >= 0 && good[i]!.week! <= first.week!; i--) first = good[i]!;
  const moved = last.week! - first.week!;
  if (first === last || moved <= 0) {
    lines.push(`  ${good.length} reading${good.length === 1 ? "" : "s"} so far. What a percent costs can be worked out once the meter has moved between readings.`);
    return lines.join("\n");
  }
  const sum = (r: Reading, pick: (t: Totals) => number) => Object.values(r.totals).reduce((s, t) => s + pick(t), 0);
  const d = (pick: (t: Totals) => number) => sum(last, pick) - sum(first, pick);
  const hours = Math.max(1, Math.round((Date.parse(last.at) - Date.parse(first.at)) / 3_600_000));
  lines.push(`  Over the last ${hours} h the meter moved ${moved} point${moved === 1 ? "" : "s"}${last.fable !== null && first.fable !== null ? ` (the top model's: ${last.fable - first.fable})` : ""}, while this PC used: written ${short(d((t) => t.written))}, stored for an hour ${short(d((t) => t.storedHour))}, stored for five minutes ${short(d((t) => t.storedMinutes))}, not stored ${short(d((t) => t.input))}, reread ${short(d((t) => t.reread))}.`);
  lines.push("  The meter also counts what was used on other devices and on claude.ai, so this is a rough guide until there are many readings to compare.");
  return lines.join("\n");
}

// Takes one reading and adds it to the file.
export async function takeReading(): Promise<Reading> {
  let state: State = { files: {} };
  try {
    const parsed = JSON.parse(readFileSync(STATE, "utf8"));
    if (parsed && typeof parsed.files === "object") state = parsed;
  } catch {
    // The first time: everything is read.
  }
  const totals = countEverything(join(process.env.CLAUDE_CONFIG_DIR || join(homedir(), ".claude"), "projects"), state);
  writeFileSync(STATE, JSON.stringify(state), { mode: 0o600 });
  let meter = { week: null as number | null, fable: null as number | null, resets: "" };
  try {
    meter = parseMeter(await askMeter());
  } catch (e) {
    console.error(`meter: could not be read: ${e instanceof Error ? e.message : e}`);
  }
  const reading: Reading = { at: new Date().toISOString(), ...meter, totals };
  const list = readings();
  list.push(reading);
  writeFileSync(FILE, JSON.stringify(list.slice(-MOST_READINGS)), { mode: 0o600 });
  return reading;
}

// Called by the brain: a reading soon after it starts, then one an hour, each in
// a program of its own so that reading files never holds the brain up.
export function startMeter(): void {
  const script = fileURLToPath(import.meta.url);
  const run = () => {
    try {
      const child = spawn(process.execPath, [script], { stdio: "ignore", windowsHide: true, env: process.env });
      child.on("error", () => {});
      child.unref();
    } catch {
      // No reading this hour.
    }
  };
  // Not at once: the agents are starting too.
  setTimeout(run, 90_000).unref();
  setInterval(run, 3_600_000).unref();
}

// Run by itself, it takes one reading.
if (process.argv[1] && existsSync(process.argv[1]) && fileURLToPath(import.meta.url) === process.argv[1]) {
  takeReading()
    .then((r) => {
      console.log(`meter: week ${r.week}%, top model ${r.fable}%, resets ${r.resets}`);
      process.exit(0);
    })
    .catch((e) => {
      console.error(`meter: ${e instanceof Error ? e.message : e}`);
      process.exit(1);
    });
}
