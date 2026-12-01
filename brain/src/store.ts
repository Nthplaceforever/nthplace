import { randomInt } from "node:crypto";
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import { join } from "node:path";
import { cleanSettings, type SettingValues } from "./settings.ts";

// What the brain remembers between runs: the headset pairing code, the list of
// agents and the shared settings. Kept in the user's own profile folder,
// readable only by them. ORRERY_HOME points it somewhere else, so a second
// brain can be tried out without touching the real one's file.
export const DIR = process.env.ORRERY_HOME || join(homedir(), ".orrery");
const FILE = join(DIR, "config.json");

export type Config = {
  token: string;
  // `options`: the model and other choices made for that agent.
  agents: { name: string; cwd: string; options?: Record<string, string> }[];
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
