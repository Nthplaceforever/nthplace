import { readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import type { Agent } from "./agent.ts";
import { readings, type Reading } from "./meter.ts";
import { DIR } from "./store.ts";
import { agentUsage } from "./usage.ts";

// The Fable watch: when the week's limit for the top model is nearly used up,
// leads move to the next model down until the week turns over.
//
// Why. The plan has a weekly limit of its own for the top model (Fable). A lead
// runs on it, because splitting a goal well is where the top model pays. But a
// lead that hits that limit stops dead in the middle of a team's work, and
// then nothing gets planned at all. So before that happens, at a number the
// user sets (75%, his choice, unless changed), each lead is moved to the fallback model
// (Opus), and moved back when the meter has dropped again after its reset.
//
// How. The meter is read hourly (meter.ts). Every few minutes this looks at the
// latest reading. A lead is only touched at a quiet moment: idle, with none of
// its workers busy. Moving model means the next reply would store the whole
// conversation again in the new model, so a lead with a long conversation is
// given a fresh start at the same time (fresh.ts), which costs less than that.
// The user is told each time, in every viewer.
//
// Settings, in <brain folder>/models.json (made on first use):
//   { "fableLimit": 75, "fallback": "opus", "moved": { "<lead>": "<its model before>" } }
// "fableLimit": 0 switches the watch off.

export type ModelSettings = { fableLimit: number; fallback: string; moved: Record<string, string> };
const FILE = join(DIR, "models.json");
const BACK_BELOW = 10; // points under the limit before leads move back (the meter falls to 0 at the reset)
const STALE_MS = 3 * 3_600_000; // a reading older than this says nothing about now
const LONG = 60_000; // tokens: a conversation worth a fresh start when its model changes

export function loadModelSettings(file = FILE): ModelSettings {
  const settings: ModelSettings = { fableLimit: 75, fallback: "opus", moved: {} };
  try {
    const parsed = JSON.parse(readFileSync(file, "utf8"));
    if (typeof parsed.fableLimit === "number" && parsed.fableLimit >= 0 && parsed.fableLimit <= 100) settings.fableLimit = parsed.fableLimit;
    if (typeof parsed.fallback === "string" && parsed.fallback) settings.fallback = parsed.fallback;
    if (parsed.moved && typeof parsed.moved === "object") for (const [name, model] of Object.entries(parsed.moved)) if (typeof model === "string") settings.moved[name] = model;
  } catch {
    // None yet: the defaults.
  }
  return settings;
}

// What the latest reading asks for: move leads off the top model, move them
// back, or leave things as they are. A missing, unreadable or old reading asks
// for nothing.
export function whatNow(reading: Pick<Reading, "at" | "fable"> | undefined, fableLimit: number, now = Date.now()): "off" | "back" | "stay" {
  if (!reading || reading.fable === null || fableLimit <= 0) return "stay";
  const at = Date.parse(reading.at);
  if (Number.isNaN(at) || now - at > STALE_MS) return "stay";
  if (reading.fable >= fableLimit) return "off";
  if (reading.fable < fableLimit - BACK_BELOW) return "back";
  return "stay";
}

// True for a model choice that is the top model: named so, or the account's default (which is it).
export function isTopModel(value: string, label: string): boolean {
  return value === "default" || /fable/i.test(`${value} ${label}`);
}

type Hooks = {
  agents: Map<string, Agent>;
  isLead: (name: string) => boolean;
  teamBusy: (name: string) => boolean;
  // Gives an agent a fresh start; the reason it cannot, or null.
  freshStart: (name: string) => string | null;
  tell: (message: string, agent?: string) => void;
};

let hooks: Hooks;
const busy = new Set<string>();

async function setModel(agent: Agent, word: string): Promise<{ from: string; label: string } | null> {
  const option = agent.snapshot().options.find((o) => o.id === "model");
  if (!option) return null;
  const lower = word.toLowerCase();
  const found = option.choices.find((c) => c.value.toLowerCase() === lower) ?? option.choices.find((c) => `${c.value} ${c.name}`.toLowerCase().includes(lower));
  if (!found || found.value === option.value) return null;
  await agent.setOption("model", found.value);
  return { from: option.value, label: found.value === "default" ? "the account's default model" : found.name };
}

export async function checkModels(now = Date.now()): Promise<void> {
  const settings = loadModelSettings();
  const reading = readings().at(-1);
  const ask = whatNow(reading, settings.fableLimit, now);
  if (ask === "stay") return;
  let changed = false;
  for (const agent of hooks.agents.values()) {
    const name = agent.name;
    if (!hooks.isLead(name) || busy.has(name)) continue;
    // Only at a quiet moment.
    if ((agent.state !== "idle" && agent.state !== "done") || hooks.teamBusy(name)) continue;
    const option = agent.snapshot().options.find((o) => o.id === "model");
    if (!option) continue;
    const moveOff = ask === "off" && isTopModel(option.value, option.label);
    const moveBack = ask === "back" && settings.moved[name] !== undefined;
    if (!moveOff && !moveBack) continue;
    busy.add(name);
    try {
      const done = await setModel(agent, moveOff ? settings.fallback : settings.moved[name]!);
      if (moveBack) delete settings.moved[name];
      if (!done) {
        changed = changed || moveBack;
        continue;
      }
      if (moveOff) settings.moved[name] = done.from;
      changed = true;
      // In another model its whole conversation would be stored again; a long one starts afresh instead.
      const long = agentUsage(name, agent.sessionId, undefined, undefined, agent.kind).context >= LONG;
      const fresh = long ? hooks.freshStart(name) === null : false;
      hooks.tell(
        (moveOff
          ? `The week's limit for the top model is at ${reading!.fable}% (it resets ${reading!.resets || "soon"}). ${name} now runs on ${done.label} until then, so that it does not stop in the middle of its work.`
          : `The week's limit for the top model is back down to ${reading!.fable}%. ${name} is on ${done.label} again.`) + (fresh ? " Its conversation was started afresh from a handoff note, which costs less than carrying it over." : ""),
        name,
      );
    } catch (e) {
      console.error(`  models: ${name} could not change model: ${e instanceof Error ? e.message : e}`);
    } finally {
      busy.delete(name);
    }
  }
  if (changed) {
    try {
      writeFileSync(FILE, JSON.stringify(settings, null, 2) + "\n", { mode: 0o600 });
    } catch (e) {
      console.error(`  models: could not save ${FILE}: ${e instanceof Error ? e.message : e}`);
    }
  }
}

export function startModels(h: Hooks): void {
  hooks = h;
  const every = Number(process.env.NTHPLACE_MODELS_EVERY_MS) || 5 * 60_000;
  setTimeout(() => void checkModels(), Math.min(every, 30_000)).unref();
  setInterval(() => void checkModels(), every).unref();
}
