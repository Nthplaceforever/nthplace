import { randomInt } from "node:crypto";
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import { join } from "node:path";
import { cleanSettings, type SettingValues } from "./settings.ts";

// What the brain remembers between runs: the headset pairing code, the list of
// agents and the shared settings. Kept in the user's own profile folder,
// readable only by them. NTHPLACE_HOME points it somewhere else, so a second
// brain can be tried out without touching the real one's file.
//
// The folder is ~/.nthplace. A PC set up when the project was called Orrery has
// ~/.orrery instead, and keeps it: agents' conversations and their copies of the
// code are tied to the paths inside it, so it is never moved or renamed here.
// ORRERY_HOME is still read, for scripts written before the rename.
function home(): string {
  const set = process.env.NTHPLACE_HOME || process.env.ORRERY_HOME;
  if (set) return set;
  const now = join(homedir(), ".nthplace");
  const before = join(homedir(), ".orrery");
  return !existsSync(now) && existsSync(before) ? before : now;
}
export const DIR = home();
// True when a folder for trying things out was named, so this is not the user's real brain.
export const TRYING = Boolean(process.env.NTHPLACE_HOME || process.env.ORRERY_HOME);
const FILE = join(DIR, "config.json");

export type Config = {
  token: string;
  // `options`: the model and other choices made for that agent. `kind`: its
  // agent program ("claude" when missing, as in files from before there was a choice).
  agents: { name: string; cwd: string; kind?: string; options?: Record<string, string> }[];
  settings: SettingValues;
};

// No 0/O or 1/I, so the code is easy to read off a screen and type.
const ALPHABET = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
const TOKEN_LENGTH = 8;

function newToken(): string {
  let token = "";
  for (let i = 0; i < TOKEN_LENGTH; i++) token += ALPHABET[randomInt(ALPHABET.length)];
  return token;
}

// "k7qm-4xtp" and "K7QM4XTP" are the same code.
export function normalizeToken(text: string): string {
  return text.toUpperCase().replace(/[^A-Z0-9]/g, "");
}

export function formatToken(token: string): string {
  return `${token.slice(0, 4)}-${token.slice(4)}`;
}

export function loadConfig(): Config {
  let config: Config = { token: "", agents: [], settings: cleanSettings(null) };
  try {
    const parsed = JSON.parse(readFileSync(FILE, "utf8"));
    if (typeof parsed.token === "string") config.token = normalizeToken(parsed.token);
    if (Array.isArray(parsed.agents)) {
      config.agents = parsed.agents.filter(
        (a: unknown): a is Config["agents"][number] =>
          !!a && typeof (a as { name?: unknown }).name === "string" && typeof (a as { cwd?: unknown }).cwd === "string",
      );
    }
    config.settings = cleanSettings(parsed.settings);
  } catch {
    // First run, or an unreadable file: start fresh.
  }
  if (config.token.length !== TOKEN_LENGTH) {
    config.token = newToken();
    saveConfig(config);
  }
  return config;
}

export function saveConfig(config: Config): void {
  try {
    mkdirSync(DIR, { recursive: true });
    writeFileSync(FILE, JSON.stringify(config, null, 2) + "\n", { mode: 0o600 });
  } catch (e) {
    console.error(`could not save ${FILE}: ${e instanceof Error ? e.message : e}`);
  }
}
