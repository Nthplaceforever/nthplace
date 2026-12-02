// The agent programs Nthplace can run, and what differs between them. Each one
// speaks the Agent Client Protocol (ACP); everything else in agent.ts is shared.
//
// - claude: Claude Code, through the ACP adapter this package depends on.
// - gemini: Google's Gemini agent. Antigravity CLI (`agy acp`) when installed,
//   which works with a Google AI Pro plan; else Gemini CLI (`gemini --acp`),
//   which since 2026-06-18 only works with an API key or Vertex AI.
// - kiro:   Kiro CLI, Amazon's (install from kiro.dev, then `kiro-cli login`).
//   Speaks ACP with `kiro-cli acp`. It can run Amazon's open Ergo model.
//
// Safety, for any program added here (see the repository's CLAUDE.md):
// - It must ask before it changes a file or runs a command. Claude Code and
//   Gemini CLI have a mode for that ("default" in both) and the brain keeps them
//   in it. Kiro has no such mode: it asks for everything except reading files
//   in the project and a few read-only commands, as long as no "policyPreset"
//   (its auto-allow presets) is sent, and the brain never sends one.
// - Until a program has passed the live check (`node test/kindlive.mjs`, on a
//   second brain: it must ask before a write and before a command, and a "no"
//   must leave no file), it is listed in UNTRIED and only starts when the brain
//   is run with --try-agents.
// - Only Claude Code agents get tier 1 and tier 2 (rules.ts, the gatekeeper,
//   the lead): those read each request's input in Claude Code's shape. Every
//   request from another program goes to the user.
import { existsSync, readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { homedir } from "node:os";
import { dirname, join } from "node:path";
import type { AgentKind } from "./protocol.ts";

const require = createRequire(import.meta.url);

export const KIND_NAMES: Record<AgentKind, string> = { claude: "Claude Code", gemini: "Gemini", kiro: "Kiro" };

// Programs that have not yet passed the live check. Remove one only after
// `node test/kindlive.mjs <kind>` passes, and say so in the commit.
// 2026-12-01: Kiro 3.8.1 passed. Antigravity 1.5.21 failed in its "default"
// mode alone (it wrote a file without asking) and passed with
// "toolPermission": "strict" in its settings, which adapterCommand requires.
export const UNTRIED: ReadonlySet<AgentKind> = new Set<AgentKind>([]);

// The mode in which the program asks before every change, or null for a
// program without modes for that (Kiro: see above).
// Kiro 3.8's ACP modes are its bundled agents ("vibe" is the one it calls
// Default; "autonomous" must never be used), so it is held in "vibe".
export const MANUAL_MODE: Record<AgentKind, string | null> = { claude: "default", gemini: "default", kiro: "vibe" };

// The session options a viewer may see and change, in the order they are put
// back after a restart. Never list a permission mode here.
export const SHOWN_OPTIONS: Record<AgentKind, string[]> = {
  claude: ["model", "effort", "fast"],
  gemini: ["model", "thought_level"],
  kiro: ["model"],
};

// Whether the brain picks the conversation up again after a restart. Claude
// Code's adapter offers session/resume; the others offer session/load, which
// replays the whole conversation as new output, so for now they start afresh.
export const RESUMES: Record<AgentKind, boolean> = { claude: true, gemini: false, kiro: false };

// Whether requests may be decided by rules, the gatekeeper or a lead (see above).
export const USES_TIERS: Record<AgentKind, boolean> = { claude: true, gemini: false, kiro: false };

// What to tell the user when a program will not start because nobody signed in.
export const SIGN_IN: Record<AgentKind, string> = {
  claude: "Run `claude` once in a terminal and sign in.",
  gemini: "Run `agy` (Antigravity CLI) once in a terminal and sign in with Google.",
  kiro: "Run `kiro-cli login` once in a terminal.",
};
export const looksSignedOut = (message: string): boolean => /api key|auth|log(ged)? ?in|sign(ed)? ?in|credential/i.test(message);

export function isAgentKind(value: unknown): value is AgentKind {
  return value === "claude" || value === "gemini" || value === "kiro";
}

const pathDirs = (): string[] => (process.env.PATH ?? process.env.Path ?? "").split(process.platform === "win32" ? ";" : ":").filter(Boolean);

function onPath(names: string[]): string | null {
  for (const dir of pathDirs()) for (const name of names) if (existsSync(join(dir, name))) return join(dir, name);
  return null;
}

export const AGY_SETTINGS = join(homedir(), ".gemini", "antigravity-cli", "settings.json");

// true when Antigravity's own settings say to ask before every action, else
// a sentence saying why not.
export function agyIsStrict(file = AGY_SETTINGS): true | string {
  if (!existsSync(file)) return "it has no settings file yet.";
  try {
    const settings = JSON.parse(readFileSync(file, "utf8")) as { toolPermission?: unknown };
    return settings.toolPermission === "strict" ? true : `its toolPermission is ${JSON.stringify(settings.toolPermission ?? "not set")}.`;
  } catch {
    return "its settings file could not be read.";
  }
}

// How to start the program, or an error that says how to install it.
export function adapterCommand(kind: AgentKind): { command: string; args: string[] } {
  switch (kind) {
    case "claude": {
      const pkg = require.resolve("@agentclientprotocol/claude-agent-acp/package.json");
      return { command: process.execPath, args: [join(dirname(pkg), "dist", "index.js")] };
    }
    case "gemini": {
      // Antigravity CLI (`agy`) first: since 2026-06-18 Gemini CLI refuses
      // "Log in with Google" for Google AI Pro, Ultra and free accounts, and
      // agy is Google's replacement. It speaks ACP with `agy acp` and uses the
      // sign-in cached by running `agy` once.
      const agyInstalled = process.platform === "win32" ? join(process.env.LOCALAPPDATA ?? "", "agy", "bin", "agy.exe") : "";
      const agy = onPath(process.platform === "win32" ? ["agy.exe"] : ["agy"]) ?? (agyInstalled && existsSync(agyInstalled) ? agyInstalled : null);
      if (agy) {
        // In its "default" mode agy 1.5.21 still wrote files without asking
        // (2026-12-01, kindlive). Only "toolPermission": "strict" in the
        // user's agy settings made it ask, so it is required here.
        const strict = agyIsStrict();
        if (strict !== true) throw new Error(`Antigravity must be set to ask before every action before Nthplace runs it: ${strict} Add "toolPermission": "strict" to ${AGY_SETTINGS}.`);
        return { command: agy, args: ["acp"] };
      }
      // Otherwise Gemini CLI, which still works with an API key or Vertex AI.
      // npm puts a gemini.cmd beside the package on Windows. Running the
      // package's own script with this Node avoids starting a shell.
      const shim = onPath(process.platform === "win32" ? ["gemini.cmd"] : ["gemini"]);
      if (shim) {
        const pkgFile = join(dirname(shim), "node_modules", "@google", "gemini-cli", "package.json");
        if (existsSync(pkgFile)) {
          const bin = (JSON.parse(readFileSync(pkgFile, "utf8")) as { bin?: Record<string, string> }).bin?.gemini;
          if (bin) return { command: process.execPath, args: [join(dirname(pkgFile), bin), "--acp"] };
        }
        if (process.platform !== "win32") return { command: shim, args: ["--acp"] };
      }
      throw new Error("Antigravity CLI (Google's Gemini agent) is not installed on this PC. Install it from antigravity.google/docs/cli/install, then run `agy` once to sign in.");
    }
    case "kiro": {
      // The installer puts it in the user's own folder, or in Program Files
      // when run as administrator. A brain started before the install does
      // not see the new PATH, so both places are checked.
      const installed = process.platform === "win32"
        ? [join(process.env.LOCALAPPDATA ?? "", "Kiro-Cli", "kiro-cli.exe"), join(process.env.ProgramFiles ?? "C:\\Program Files", "Kiro-Cli", "kiro-cli.exe")].find((p) => existsSync(p)) ?? null
        : null;
      const program = onPath(process.platform === "win32" ? ["kiro-cli.exe"] : ["kiro-cli"]) ?? installed;
      if (!program) throw new Error("Kiro CLI is not installed on this PC. Install it from kiro.dev/cli, then run `kiro-cli login` once to sign in.");
      // v3 named outright: the default depends on the client and the machine,
      // and the older engine accepts flags that switch asking off.
      return { command: program, args: ["acp", "--agent-engine=v3"] };
    }
  }
}
