import { mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import type { OutputEntry } from "./protocol.ts";
import { DIR } from "./store.ts";

// What lets an agent carry on after the brain restarts: the id of its session
// (the agent's own memory of the conversation, which the agent program keeps on
// disk and can pick up again) and what its terminal showed. One file per agent
// name, next to the config.
const SESSIONS = join(DIR, "sessions");

export type SavedSession = {
  sessionId: string;
  cwd: string;
  nextEntryId: number;
  output: OutputEntry[];
};

function fileFor(name: string): string {
  return join(SESSIONS, `${name}.json`);
}

export function loadSession(name: string): SavedSession | null {
  try {
    const parsed = JSON.parse(readFileSync(fileFor(name), "utf8"));
    if (typeof parsed.sessionId !== "string" || typeof parsed.cwd !== "string" || !Array.isArray(parsed.output)) return null;
    const output: OutputEntry[] = parsed.output.filter(
      (e: unknown): e is OutputEntry =>
        !!e &&
        typeof (e as OutputEntry).id === "number" &&
        typeof (e as OutputEntry).kind === "string" &&
        typeof (e as OutputEntry).text === "string",
    );
    const last = output.length ? output[output.length - 1]!.id : 0;
    const next = typeof parsed.nextEntryId === "number" ? parsed.nextEntryId : 0;
    return { sessionId: parsed.sessionId, cwd: parsed.cwd, nextEntryId: Math.max(next, last + 1), output };
  } catch {
    return null; // nothing saved, or an unreadable file
  }
}

export function saveSession(name: string, session: SavedSession): void {
  try {
    mkdirSync(SESSIONS, { recursive: true });
    writeFileSync(fileFor(name), JSON.stringify(session) + "\n", { mode: 0o600 });
  } catch (e) {
    console.error(`could not save the conversation of ${name}: ${e instanceof Error ? e.message : e}`);
  }
}

export function forgetSession(name: string): void {
  try {
    rmSync(fileFor(name), { force: true });
  } catch {
    // Nothing to forget.
  }
}
