#!/usr/bin/env node
// Keeps the brain running. Nthplace.cmd starts this, and this starts the brain.
//
//   - When the brain exits asking to be restarted (from the dashboard or the
//     headset), it is started again. Agents pick their conversations back up.
//   - Once the brain has run for a minute, a copy of its code is kept as
//     "the last version that worked".
//   - If new brain code fails to start, that copy is run instead, so there is
//     always a working Nthplace to fix the problem from. Asking for a restart
//     tries the new code again.
//
// Closing the window, or Ctrl+C, stops everything.

import { spawn } from "node:child_process";
import { cpSync, existsSync, mkdirSync, rmSync, symlinkSync } from "node:fs";
import { homedir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const RESTART = 75;            // the brain's exit code for "start me again"
const WORKED_AFTER_MS = Number(process.env.NTHPLACE_WORKED_AFTER_MS) || 60_000;
const FAILED_WITHIN_MS = 20_000;

const brain = dirname(fileURLToPath(import.meta.url));
// The settings folder, found the same way as in src/store.ts (keep the two the
// same): a PC set up before the rename keeps ~/.orrery. Making ~/.nthplace here
// on such a PC would make the brain switch to it, empty, at its next start.
function settingsFolder() {
  const set = process.env.NTHPLACE_HOME || process.env.ORRERY_HOME;
  if (set) return set;
  const now = join(homedir(), ".nthplace");
  const before = join(homedir(), ".orrery");
  return !existsSync(now) && existsSync(before) ? before : now;
}
const home = settingsFolder();
const good = join(home, "brain-good");
const args = process.argv.slice(2);

let runningGoodCopy = false;

function keepAsGood() {
  rmSync(good, { recursive: true, force: true });
  mkdirSync(good, { recursive: true });
  cpSync(join(brain, "src"), join(good, "src"), { recursive: true });
  cpSync(join(brain, "public"), join(good, "public"), { recursive: true });
  cpSync(join(brain, "package.json"), join(good, "package.json"));
  // The copy uses the same installed packages, through a link.
  symlinkSync(join(brain, "node_modules"), join(good, "node_modules"), "junction");
}

function start() {
  const from = runningGoodCopy ? good : brain;
  const started = Date.now();
  const marker = runningGoodCopy
    ? null
    : setTimeout(() => {
        try {
          keepAsGood();
        } catch (e) {
          console.error(`  could not keep a copy of the working brain: ${e instanceof Error ? e.message : e}`);
        }
      }, WORKED_AFTER_MS);

  const child = spawn(process.execPath, [join(from, "src", "index.ts"), ...args], { stdio: "inherit", cwd: brain });
  child.on("error", (e) => {
    console.error(`Could not start the brain: ${e.message}`);
    process.exit(1);
  });
  child.on("exit", (code) => {
    if (marker) clearTimeout(marker);

    if (code === RESTART) {
      runningGoodCopy = false;
      console.log("\nRestarting the brain...\n");
      start();
      return;
    }
    if (code === 0 || code === null) process.exit(0);

    const failedToStart = Date.now() - started < FAILED_WITHIN_MS;
    if (failedToStart && !runningGoodCopy && existsSync(join(good, "src", "index.ts"))) {
      console.log("\n==============================================================");
      console.log(" The brain's new code did not start (see the error above).");
      console.log(" Running the last version that worked instead.");
      console.log(" Fix the code, then use Restart to try the new code again.");
      console.log("==============================================================\n");
      runningGoodCopy = true;
      start();
      return;
    }
    process.exit(code);
  });
}

start();
