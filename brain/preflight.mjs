// Checks what Nthplace needs before it starts, and says in plain words what is
// missing. Nthplace.cmd runs it first. Written in plain JavaScript on purpose,
// so it runs (and can say "update Node") even on a Node that is too old to run
// the rest of the brain.
//
//   exit 0  everything needed is there (a missing Claude sign-in is only a warning)
//   exit 1  something must be fixed first; the message says what

import { existsSync } from "node:fs";
import { homedir } from "node:os";
import { join } from "node:path";

// The brain is TypeScript run directly by Node, which Node does by itself from
// 22.18 on (and from 23.6 on the 23 line).
const NEED = [22, 18];
const [major, minor] = process.versions.node.split(".").map(Number);
const newEnough = major > NEED[0] || (major === NEED[0] && minor >= NEED[1]);

const line = "------------------------------------------------------------";
let stop = false;

if (!newEnough) {
  stop = true;
  console.log(line);
  console.log(`Nthplace needs Node ${NEED.join(".")} or newer. This PC has Node ${process.versions.node}.`);
  console.log("Install the current LTS version from https://nodejs.org, close this window,");
  console.log("and double-click Nthplace.cmd again.");
  console.log(line);
}

// Claude Code keeps its sign-in in ~/.claude/.credentials.json. An API key or
// a token in the environment works too. Anything else (a system keychain, a
// company setup) cannot be seen from here, so this is a warning, not a stop.
const signedIn =
  existsSync(join(homedir(), ".claude", ".credentials.json")) ||
  Boolean(process.env.ANTHROPIC_API_KEY) ||
  Boolean(process.env.CLAUDE_CODE_OAUTH_TOKEN);
if (!signedIn) {
  console.log(line);
  console.log("Claude Code does not seem to be signed in on this PC.");
  console.log("Agents will not start until it is. To sign in:");
  console.log("  1. Open a new terminal (PowerShell).");
  console.log("  2. Run:   npm install -g @anthropic-ai/claude-code");
  console.log("  3. Run:   claude");
  console.log("     and follow its steps to sign in with your Claude account.");
  console.log("Then close this window and double-click Nthplace.cmd again.");
  console.log("(If you sign in some other way, ignore this: Nthplace carries on.)");
  console.log(line);
}

process.exit(stop ? 1 : 0);
