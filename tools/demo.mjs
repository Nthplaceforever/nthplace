#!/usr/bin/env node
// The demo kit: throwaway projects to film Nthplace with, so nothing private is
// on camera and every take starts from the same place.
//
//   node tools/demo.mjs reset [folder]    make the demo folder, or wipe and remake it
//   node tools/demo.mjs status [folder]   what is in it now
//
// The folder defaults to nebula-demo in the home folder. It holds two small git
// repositories (demo-site, demo-notes) and, once a demo brain has run, that
// brain's own folder (brain-home), including its workers' copies.
//
// It only ever wipes a folder it made itself (it leaves a marker file there).
// It never starts or stops a brain; it prints the commands for you to run.

import { spawnSync } from "node:child_process";
import { existsSync, lstatSync, mkdirSync, readdirSync, readFileSync, realpathSync, rmSync, writeFileSync } from "node:fs";
import { request } from "node:http";
import { connect } from "node:net";
import { homedir } from "node:os";
import { dirname, join, resolve, sep } from "node:path";
import { fileURLToPath } from "node:url";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const MARKER = ".nebula-demo";
const MADE_BY = "tools/demo.mjs";
const REPOS = ["demo-site", "demo-notes"];
const REHEARSAL_PORT = 4480; // dashboard only
const HEADSET_PORT = 4477;   // the only port the headset app looks for
const GOAL = "Add a dark theme, a pricing section and a contact form. One worker each, and follow the README about who changes which file.";

const say = (text = "") => console.log(text);
const fail = (text) => { console.error("\nSTOPPED: " + text); process.exit(1); };

// --- the projects ------------------------------------------------------------

const text = (...lines) => lines.join("\n") + "\n";

const SITE = {
  "index.html": text(
    '<!doctype html>',
    '<html lang="en">',
    '<head>',
    '  <meta charset="utf-8">',
    '  <meta name="viewport" content="width=device-width, initial-scale=1">',
    '  <title>Lantern - a desk lamp that follows the day</title>',
    '  <link rel="stylesheet" href="styles.css">',
    '  <link rel="stylesheet" href="pricing.css">',
    '  <link rel="stylesheet" href="contact.css">',
    '  <link rel="stylesheet" href="theme.css">',
    '</head>',
    '<body>',
    '  <header id="top">',
    '    <strong>Lantern</strong>',
    '    <span>A desk lamp that follows the day</span>',
    '  </header>',
    '',
    '  <main>',
    '    <section id="hero">',
    '      <h1>Light that keeps up with you.</h1>',
    '      <p>Bright and cool in the morning, warm and low at night.</p>',
    '    </section>',
    '',
    '    <section id="features">',
    '      <article><h2>Follows the sun</h2><p>Colour shifts through the day.</p></article>',
    '      <article><h2>One dial</h2><p>Turn for brightness. Press for off.</p></article>',
    '      <article><h2>No account</h2><p>It works out of the box.</p></article>',
    '    </section>',
    '',
    '    <!-- PRICING: the pricing section replaces this comment. -->',
    '',
    '    <section id="story">',
    '      <h2>Why we made it</h2>',
    '      <p>We wanted one lamp for early starts and late finishes.</p>',
    '    </section>',
    '',
    '    <!-- CONTACT: the contact form replaces this comment. -->',
    '  </main>',
    '',
    '  <footer>Lantern is a made-up product for a demo.</footer>',
    '</body>',
    '</html>',
  ),
  "styles.css": text(
    "/* The light theme. Colours are variables, so a theme only has to change these. */",
    ":root {",
    "  --page: #fbf8f2;",
    "  --card: #ffffff;",
    "  --text: #23201b;",
    "  --soft: #6b6459;",
    "  --accent: #c2630a;",
    "  --line: #e8e0d2;",
    "}",
    "* { box-sizing: border-box; }",
    "body { margin: 0; background: var(--page); color: var(--text); font: 20px/1.5 system-ui, sans-serif; }",
    "header, main, footer { max-width: 960px; margin: 0 auto; padding: 16px 24px; }",
    "header { display: flex; justify-content: space-between; border-bottom: 1px solid var(--line); }",
    "header strong { color: var(--accent); font-size: 1.3em; }",
    "h1 { font-size: 2.6em; line-height: 1.15; margin: 32px 0 8px; }",
    "h2 { font-size: 1.2em; margin: 0 0 4px; }",
    "p { color: var(--soft); margin: 0 0 8px; }",
    "section { margin-bottom: 32px; }",
    "#features { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 16px; }",
    "article { background: var(--card); border: 1px solid var(--line); border-radius: 12px; padding: 16px; }",
    "footer { color: var(--soft); border-top: 1px solid var(--line); font-size: 0.8em; }",
  ),
  "pricing.css": text("/* Styles for the pricing section go here. */"),
  "contact.css": text("/* Styles for the contact form go here. */"),
  "theme.css": text("/* The dark theme goes here. This file is loaded last. */"),
  "README.md": text(
    "# demo-site",
    "",
    "A one-page site for a made-up desk lamp. No build step and no packages:",
    "open `index.html` in a browser. Check it with `npm test`.",
    "",
    "## Three tasks, and the only files each may change",
    "",
    "| Task | Files |",
    "| --- | --- |",
    "| Dark theme | `theme.css` |",
    "| Pricing section | the PRICING comment in `index.html`, and `pricing.css` |",
    "| Contact form | the CONTACT comment in `index.html`, and `contact.css` |",
    "",
    "- Dark theme: dark by default, by changing the colour variables from `styles.css`.",
    "- Pricing: `<section id=\"pricing\">` with two or three plans.",
    "- Contact: `<section id=\"contact\">` with name, email and message. It sends nothing.",
    "- Use the colour variables, so new parts follow the theme.",
    "- Do not change this README, `styles.css`, `package.json` or the test.",
  ),
  "package.json": text(
    "{",
    '  "name": "demo-site",',
    '  "version": "1.0.0",',
    '  "private": true,',
    '  "type": "module",',
    '  "scripts": { "test": "node test/page.test.mjs" }',
    "}",
  ),
  "test/page.test.mjs": text(
    '// Checks that the page still has its parts. No packages needed.',
    'import assert from "node:assert/strict";',
    'import { existsSync, readFileSync } from "node:fs";',
    '',
    'const here = (name) => new URL("../" + name, import.meta.url);',
    'const page = readFileSync(here("index.html"), "utf8");',
    '',
    'for (const id of ["top", "hero", "features", "story"]) {',
    '  assert.ok(page.includes(`id="${id}"`), `the page has lost its "${id}" part`);',
    '}',
    'assert.ok(page.includes("<footer>"), "the page has lost its footer");',
    'for (const [, sheet] of page.matchAll(/<link rel="stylesheet" href="([^"]+)">/g)) {',
    '  assert.ok(existsSync(here(sheet)), `${sheet} is linked but missing`);',
    '}',
    '// The new sections are optional until they are built, but never doubled.',
    'for (const id of ["pricing", "contact"]) {',
    '  assert.ok(page.split(`id="${id}"`).length <= 2, `there is more than one "${id}" section`);',
    '}',
    'console.log("The page has its expected sections.");',
  ),
};

const NOTES = {
  "README.txt": text(
    "Notes for Lantern, a made-up desk lamp.",
    "",
    "release-notes.txt   what changed",
    "daylight.txt        how the lamp picks its colour",
    "ideas.txt           things to try later",
  ),
  "release-notes.txt": text(
    "Version 1.2",
    "",
    "- The dial now repsonds faster.",
    "- Fixed a flicker at the lowest brightness.",
    "- The lamp remembers it's last setting after a power cut.",
  ),
  "daylight.txt": text(
    "How the lamp picks its colour",
    "",
    "Warmth is measured in kelvin: low is orange, high is blue-white.",
    "",
    "  night = 2200",
    "  noon  = 5500",
    "  sun   = max(0, sin(pi * (hour - sunrise) / (sunset - sunrise)))",
    "  warmth = night + (noon - night) * sun",
    "",
    "Before sunrise and after sunset, sun is treated as 0.",
    "The lamp moves toward the new warmth by at most 50 kelvin a minute,",
    "so nobody sees it change.",
  ),
  "ideas.txt": text(
    "Ideas",
    "",
    "- A travel version that folds flat.",
    "- A seting to start warmer on dark winter mornings.",
    "- Let two lamps in one room match each other.",
  ),
};

const FILES = { "demo-site": SITE, "demo-notes": NOTES };

// --- git ---------------------------------------------------------------------

// Variables that would point git somewhere else, or sign the commit as the user.
const gitEnv = Object.fromEntries(Object.entries(process.env).filter(([key]) => !/^GIT_/i.test(key)));

function git(folder, ...args) {
  const done = spawnSync("git", ["-C", folder, ...args], { encoding: "utf8", windowsHide: true, env: gitEnv });
  if (done.error) fail(`git could not be run: ${done.error.message}`);
  if (done.status !== 0) fail(`git ${args.join(" ")} failed in ${folder}:\n${done.stderr.trim()}`);
  return done.stdout.trim();
}

// Only a folder with its own .git is asked anything; otherwise git would answer
// for whatever repository happens to surround it.
const isRepo = (folder) => existsSync(join(folder, ".git"));

function makeRepo(folder, files) {
  for (const [name, contents] of Object.entries(files)) {
    const path = join(folder, name);
    mkdirSync(dirname(path), { recursive: true });
    writeFileSync(path, contents);
  }
  git(folder, "init", "-q");
  git(folder, "symbolic-ref", "HEAD", "refs/heads/main");
  // All of this is for this repository only.
  git(folder, "config", "user.name", "Nthplace Demo");
  git(folder, "config", "user.email", "demo@example.invalid");
  git(folder, "config", "commit.gpgsign", "false");
  git(folder, "config", "core.autocrlf", "false");
  git(folder, "config", "core.hooksPath", ".git/hooks");
  git(folder, "add", "-A");
  git(folder, "commit", "-q", "-m", "Start of the demo");
}

// Copies of a repository that live outside the demo folder.
function outsideCopies(repo, folder) {
  if (!isRepo(repo)) return [];
  const real = (path) => { try { return realpathSync.native(path).toLowerCase(); } catch { return resolve(path).toLowerCase(); } };
  const base = real(folder) + sep;
  return git(repo, "worktree", "list", "--porcelain")
    .split(/\r?\n/)
    .filter((line) => line.startsWith("worktree "))
    .map((line) => resolve(line.slice(9)))
    .filter((path) => existsSync(path) && !(real(path) + sep).startsWith(base));
}

// --- the folder --------------------------------------------------------------

function madeByUs(folder) {
  try {
    // A link to a folder is refused: wiping through it would empty something else.
    if (lstatSync(folder).isSymbolicLink()) return false;
    return JSON.parse(readFileSync(join(folder, MARKER), "utf8")).madeBy === MADE_BY;
  } catch {
    return false;
  }
}

const listening = (port) => new Promise((done) => {
  const socket = connect({ host: "127.0.0.1", port });
  const answer = (yes) => { socket.destroy(); done(yes); };
  socket.setTimeout(1000, () => answer(false));
  socket.on("connect", () => answer(true));
  socket.on("error", () => answer(false));
});

// Whether the brain on this port is the demo's own: only it accepts that secret.
// (Your own brain refuses, and notes that in its window.)
const answersTo = (port, secret) => new Promise((done) => {
  const asking = request({ host: "127.0.0.1", port, path: "/ws", timeout: 2000, headers: {
    Connection: "Upgrade", Upgrade: "websocket", "Sec-WebSocket-Version": "13",
    "Sec-WebSocket-Key": Buffer.alloc(16).toString("base64"), "X-Nthplace-Token": secret,
  } });
  asking.on("upgrade", (_response, socket) => { socket.destroy(); done(true); });
  asking.on("response", (response) => { response.resume(); done(false); });
  asking.on("timeout", () => asking.destroy());
  asking.on("error", () => done(false));
  asking.on("close", () => done(false));
  asking.end();
});

// The demo brain's pairing secret, kept across resets so the headset does not
// have to pair again for every take.
function savedSecret(home) {
  try {
    const { token } = JSON.parse(readFileSync(join(home, "config.json"), "utf8"));
    return typeof token === "string" && /^[A-Z0-9]{8}$/.test(token) ? token : null;
  } catch {
    return null;
  }
}

async function reset(folder) {
  if (existsSync(folder) && !madeByUs(folder)) {
    fail(`${folder}\nalready exists and this script did not make it (no ${MARKER} marker), so it will not be touched.\nName a folder that does not exist yet.`);
  }
  if (await listening(REHEARSAL_PORT)) {
    fail(`something is listening on port ${REHEARSAL_PORT}, probably the demo brain. Close it, then reset again.`);
  }

  const home = join(folder, "brain-home");
  const secret = savedSecret(home);
  if (secret && (await answersTo(HEADSET_PORT, secret))) {
    fail(`the demo brain is running on port ${HEADSET_PORT}. Close it, then reset again.`);
  }
  const leftBehind = REPOS.flatMap((name) => outsideCopies(join(folder, name), folder));

  if (!existsSync(folder)) {
    mkdirSync(folder, { recursive: true });
  }
  writeFileSync(join(folder, MARKER), JSON.stringify({ madeBy: MADE_BY, note: "Everything in this folder is wiped by: node tools/demo.mjs reset" }, null, 2) + "\n");

  // Everything but the marker goes, worker copies and agent branches with it. The
  // marker stays, so a wipe that stops half way can simply be run again.
  // Links (a copy's node_modules) are removed as links; their targets stay.
  try {
    for (const entry of readdirSync(folder)) {
      if (entry !== MARKER) rmSync(join(folder, entry), { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
    }
  } catch (e) {
    fail(`could not wipe everything: ${e.message}\nClose the demo brain and any window or editor open in that folder, then reset again.`);
  }

  for (const name of REPOS) makeRepo(join(folder, name), FILES[name]);
  if (secret) {
    mkdirSync(home, { recursive: true });
    writeFileSync(join(home, "config.json"), JSON.stringify({ token: secret, agents: [] }, null, 2) + "\n", { mode: 0o600 });
  }

  say(`Demo folder ready: ${folder}`);
  say(secret ? "Kept the demo brain's pairing secret from last time." : "The demo brain has no pairing secret yet.");
  if (leftBehind.length) {
    say("\nWARNING: these copies of the old demo repositories are outside the demo folder.");
    say("They were NOT deleted, and no longer work. Another brain probably made them;");
    say("remove its agents, then delete these folders yourself:");
    for (const path of leftBehind) say("  " + path);
  }
  instructions(folder, home);
}

// A value in a PowerShell command: single quotes, so nothing inside is read as code.
const quoted = (value) => "'" + value.replaceAll("'", "''") + "'";

function brainCommand(folder, home, flags) {
  const agents = [["explain", "demo-notes"], ["editor", "demo-notes"]]
    .map(([name, repo]) => quoted(`${name}=${join(folder, repo)}`)).join(" ");
  return `$env:NTHPLACE_HOME = ${quoted(home)}; node ${quoted(join(root, "brain", "src", "index.ts"))} ${flags} --no-guide ${agents}`;
}

function instructions(folder, home) {
  say(`
Commands are for PowerShell. Use a new window for the demo brain, and close it
afterwards (NTHPLACE_HOME stays set in that window). This script starts nothing.

A. REHEARSE on the dashboard (your own brain can keep running)

  ${brainCommand(folder, home, `--port ${REHEARSAL_PORT}`)}

  Dashboard: http://127.0.0.1:${REHEARSAL_PORT}
  The headset cannot use this one: it only looks for port ${HEADSET_PORT}.

B. FILM in the headset (the demo brain takes your own brain's place)

  First, when your agents are idle, close your own Nthplace window. Then:

  ${brainCommand(folder, home, `--lan --port ${HEADSET_PORT}`)}

  Dashboard: http://127.0.0.1:${HEADSET_PORT}
  Open Nthplace in the headset on the same Wi-Fi and click Allow next to its number.
  (It pairs with the demo brain; it will pair again when you go back to yours.)

  Once paired, to use the USB cable instead of Wi-Fi:  adb reverse tcp:${HEADSET_PORT} tcp:${HEADSET_PORT}
  To undo it:                                          adb reverse --remove tcp:${HEADSET_PORT}

C. In either case, add the lead on the dashboard's new-agent form:
     name    lead
     folder  ${join(folder, "demo-site")}
     tick    lead
   Wait for it to say it is ready, then give it this goal:

  ${GOAL}

The page to show:  ${join(folder, "demo-site", "index.html")}`);
}

function status(folder) {
  if (!existsSync(folder)) return say(`${folder}\ndoes not exist. Make it with: node tools/demo.mjs reset`);
  say(folder);
  say(madeByUs(folder) ? "Made by this script." : `NOT made by this script (no ${MARKER} marker); reset will refuse it.`);
  for (const name of REPOS) {
    const repo = join(folder, name);
    if (!isRepo(repo)) { say(`\n${name}: not there, or not a git repository`); continue; }
    const changes = git(repo, "status", "--porcelain").split(/\r?\n/).filter(Boolean);
    const branches = git(repo, "for-each-ref", "--format=%(refname:short)", "refs/heads/agent").split(/\r?\n/).filter(Boolean);
    say(`\n${name}`);
    say(`  branch:         ${git(repo, "branch", "--show-current") || "(none)"}`);
    say(`  last commit:    ${git(repo, "log", "-1", "--format=%h %s")}`);
    say(`  clean:          ${changes.length ? `no, ${changes.length} change(s)` : "yes"}`);
    for (const line of changes.slice(0, 10)) say(`    ${line}`);
    say(`  agent branches: ${branches.join(", ") || "none"}`);
  }
}

// --- run ---------------------------------------------------------------------

const [command, given, ...extra] = process.argv.slice(2);
if (!["reset", "status"].includes(command) || extra.length || given?.startsWith("-")) {
  console.error("usage: node tools/demo.mjs reset [folder]\n       node tools/demo.mjs status [folder]\nPut quotes round a folder with spaces in its name.");
  process.exit(1);
}
const folder = resolve(given || join(homedir(), "nebula-demo"));
if (command === "reset") await reset(folder);
else status(folder);
