// Makes the PC download: one ZIP a person unpacks and double-clicks, with Node
// inside, so nothing has to be installed first and the source does not have
// to be downloaded.
//
//   node tools/package.mjs 0.2.0     writes dist/Nthplace-windows-0.2.0.zip
//
// What goes in it:
//   Nthplace.cmd      the same start file as the repository's; it uses the
//                     Node in the folder beside it when there is one
//   node/             Node for Windows, as nodejs.org ships it (with npm),
//                     checked against nodejs.org's own SHA-256 list
//   brain/            the PC program, as committed on main, without its tests
//   relay/public/     the phone page, which the brain serves
//   LICENSE.md, README.txt
//
// What does not: the brain's packages (node_modules). One of them is Claude
// Code itself, which is Anthropic's and is not ours to hand out, so the first
// start fetches the packages from npm as it always has (about a minute).
//
// Files come from git (what is committed), never from the working folder, so
// an agent's unfinished work cannot end up in a download.
import { execFileSync } from "node:child_process";
import { createHash } from "node:crypto";
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const repo = join(dirname(fileURLToPath(import.meta.url)), "..");
const version = process.argv[2];
if (!/^\d+\.\d+\.\d+$/.test(version ?? "")) {
  console.error("Say which version: node tools/package.mjs 0.2.0");
  process.exit(1);
}
// The Node that goes inside: the one this PC runs the brain with, so the
// download starts with a version that is known to work.
const NODE = process.versions.node;
const nodeName = `node-v${NODE}-win-x64`;
const dist = join(repo, "dist");
const name = `Nthplace-windows-${version}`;
const stage = join(dist, name);
const zip = join(dist, name + ".zip");

const git = (...args) => execFileSync("git", ["-C", repo, ...args], { encoding: "utf8", maxBuffer: 64 * 1024 * 1024, windowsHide: true }).trim();
const KEEP = (f) =>
  f === "Nthplace.cmd" || f === "LICENSE.md" || f.startsWith("relay/public/") ||
  (f.startsWith("brain/") && !f.startsWith("brain/test/") && f !== "brain/CLAUDE.md");

rmSync(stage, { recursive: true, force: true });
rmSync(zip, { force: true });
mkdirSync(stage, { recursive: true });

const files = git("ls-tree", "-r", "--name-only", "HEAD").split("\n").filter(KEEP);
for (const need of ["Nthplace.cmd", "brain/package.json", "brain/package-lock.json", "brain/src/index.ts", "brain/supervise.mjs", "brain/preflight.mjs", "relay/public/index.html"]) {
  if (!files.includes(need)) {
    console.error(`Nothing packaged: ${need} is not committed on this branch.`);
    process.exit(1);
  }
}
for (const file of files) {
  const data = execFileSync("git", ["-C", repo, "show", `HEAD:${file}`], { maxBuffer: 256 * 1024 * 1024, windowsHide: true });
  const to = join(stage, file);
  mkdirSync(dirname(to), { recursive: true });
  // A .cmd file with Unix line ends misreads its own labels on Windows.
  writeFileSync(to, file.endsWith(".cmd") ? data.toString("utf8").replace(/\r?\n/g, "\r\n") : data);
}

// Node itself, from nodejs.org, checked against the list it publishes.
const cache = join(dist, "cache");
mkdirSync(cache, { recursive: true });
const nodeZip = join(cache, nodeName + ".zip");
const base = `https://nodejs.org/dist/v${NODE}/`;
if (!existsSync(nodeZip)) {
  console.log(`fetching ${nodeName}.zip from nodejs.org...`);
  const got = await fetch(base + nodeName + ".zip");
  if (!got.ok) throw new Error(`nodejs.org answered ${got.status} for ${nodeName}.zip`);
  writeFileSync(nodeZip, Buffer.from(await got.arrayBuffer()));
}
const sums = await (await fetch(base + "SHASUMS256.txt")).text();
const wanted = sums.split("\n").find((l) => l.trim().endsWith("  " + nodeName + ".zip"))?.split(/\s+/)[0];
const has = createHash("sha256").update(readFileSync(nodeZip)).digest("hex");
if (!wanted || wanted !== has) {
  rmSync(nodeZip, { force: true });
  console.error(`Nothing packaged: ${nodeName}.zip does not match nodejs.org's SHA-256 (${wanted ?? "not listed"} against ${has}). It was deleted; run this again.`);
  process.exit(1);
}
// Windows' own tar reads and writes zip files.
const tar = join(process.env.SystemRoot ?? "C:\\Windows", "System32", "tar.exe");
execFileSync(tar, ["-xf", nodeZip, "-C", stage], { windowsHide: true });
execFileSync("cmd", ["/c", "ren", join(stage, nodeName), "node"], { windowsHide: true });

writeFileSync(join(stage, "README.txt"), [
  `Nthplace ${version} for Windows`,
  "",
  "1. Double-click Nthplace.cmd.",
  "   The first start downloads what it needs (about a minute, 400 MB) and",
  "   then opens the dashboard in your browser.",
  "2. Windows may ask whether Node.js may use the network. Say yes for private",
  "   networks: that is how the headset finds this PC.",
  "",
  "You need Claude Code signed in on this PC. Nothing else has to be installed:",
  "Node is in the node folder beside this file.",
  "",
  "The headset app, the guide and the source code: https://nthplace.com",
  "",
  "Nthplace is free and open source (LICENSE.md). Node.js is in the node folder",
  "under its own licence (node/LICENSE).",
  "",
].join("\r\n"));

execFileSync(tar, ["-a", "-cf", zip, "-C", dist, name], { windowsHide: true });
const size = readFileSync(zip);
console.log(`${zip}\n${(size.length / 1024 / 1024).toFixed(1)} MB, sha256 ${createHash("sha256").update(size).digest("hex")}`);
console.log(`unpacked copy for trying: ${stage}`);
