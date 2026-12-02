// Publishes the current main code to the public repository.
//
//   node tools/publish.mjs            check, then commit and push to the public repository
//   node tools/publish.mjs --check    only look for things that must not be published
//
// Why this exists. The working repository's history holds things that should
// not be public: who wrote each commit, old notes, old pictures. So the public
// repository does not share that history. Each publish copies the files that
// git tracks on main, as they are now, into a second folder
// (~/.nthplace/public, a repository of its own), and commits them there under
// the project's name. The public history is one commit per publish.
//
// Before anything is copied out, every text file is searched for the patterns
// in ~/.nthplace/publish-block.txt (one regular expression per line, matched
// without regard to case; lines starting with # are notes). That file lists
// names, addresses and paths that must never be published, which is why it is
// kept outside the repository. Without it, or with any match, nothing is
// published. Add a pattern there whenever something personal is found.
//
// Not published: two working notes (docs/rooms-handoff.md, docs/demo-plan.md)
// and docs/screens (pictures taken from a real PC and headset,
// which nobody has checked one by one). Also not published since 2026-12-02,
// at the user's request: the website's source (site/) and the two tools that
// put it online. The public repository is for the app; the built website is
// public anyway at nthplace.com.
import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const repo = join(dirname(fileURLToPath(import.meta.url)), "..");
const home = process.env.NTHPLACE_HOME || process.env.ORRERY_HOME || (!existsSync(join(homedir(), ".nthplace")) && existsSync(join(homedir(), ".orrery")) ? join(homedir(), ".orrery") : join(homedir(), ".nthplace"));
const out = join(home, "public");
const blockFile = join(home, "publish-block.txt");
// The two old launchers stay in the working folder for existing shortcuts and are not published.
// Written as "Orr" + "ery" so that a find-and-replace of the old name can never turn this into the new launcher's name again.
const SKIP = [/^site\//, /^tools\/publish-site\.mjs$/, /^tools\/indexnow\.mjs$/, /^docs\/screens\//, /^docs\/rooms-handoff\.md$/, /^docs\/demo-plan\.md$/, /^Nebula\.cmd$/, new RegExp("^Orr" + "ery\\.cmd$")];
// What must be in every publish: without it the install steps on the site fail.
const REQUIRED = ["Nthplace.cmd", "README.md", "LICENSE.md", "brain/package.json", "brain/src/index.ts"];
const WHO = ["-c", "user.name=Nthplace", "-c", "user.email=noreply@nthplace.com", "-c", "commit.gpgsign=false"];
const checkOnly = process.argv.includes("--check");

const git = (cwd, ...args) => execFileSync("git", ["-C", cwd, ...args], { encoding: "utf8", maxBuffer: 64 * 1024 * 1024, windowsHide: true, stdio: ["ignore", "pipe", "pipe"] }).trim();

if (!existsSync(blockFile)) {
  console.error(`Nothing published: ${blockFile} is missing.\nIt lists what must never be published, one pattern per line.`);
  process.exit(1);
}
const patterns = readFileSync(blockFile, "utf8").split(/\r?\n/).map((l) => l.trim()).filter((l) => l && !l.startsWith("#")).map((l) => new RegExp(l, "i"));
if (patterns.length === 0) {
  console.error(`Nothing published: ${blockFile} lists no patterns.`);
  process.exit(1);
}

if (git(repo, "branch", "--show-current") !== "main") {
  console.error("Nothing published: the working folder is not on main.");
  process.exit(1);
}
// What is committed on main, not what happens to be in the folder.
const files = git(repo, "ls-tree", "-r", "--name-only", "HEAD").split("\n").filter((f) => f && !SKIP.some((s) => s.test(f)));
const missing = REQUIRED.filter((f) => !files.includes(f));
if (missing.length) {
  console.error(`Nothing published: these must be in the public copy and are not: ${missing.join(", ")}`);
  process.exit(1);
}

const found = [];
for (const file of files) {
  for (const pattern of patterns) if (pattern.test(file)) found.push(`${file}: its name matches ${pattern}`);
  let data;
  try {
    data = execFileSync("git", ["-C", repo, "show", `HEAD:${file}`], { maxBuffer: 256 * 1024 * 1024, windowsHide: true, stdio: ["ignore", "pipe", "pipe"] });
  } catch {
    continue;
  }
  if (data.subarray(0, 8000).includes(0)) continue; // not text
  const lines = data.toString("utf8").split("\n");
  lines.forEach((line, i) => {
    for (const pattern of patterns) if (pattern.test(line)) found.push(`${file}:${i + 1}: matches ${pattern}`);
  });
}
if (found.length) {
  console.error(`Nothing published. ${found.length} place(s) hold something on the block list:\n` + found.slice(0, 40).map((l) => "  " + l).join("\n"));
  process.exit(1);
}
console.log(`checked ${files.length} files against ${patterns.length} patterns: clean`);
if (checkOnly) process.exit(0);

// Copy the files out, replacing what was there (but keeping the public repository's own .git).
mkdirSync(out, { recursive: true });
if (!existsSync(join(out, ".git"))) git(out, "init", "-q", "-b", "main");
for (const entry of readdirSync(out)) if (entry !== ".git") rmSync(join(out, entry), { recursive: true, force: true });
for (const file of files) {
  const to = join(out, file);
  mkdirSync(dirname(to), { recursive: true });
  const data = execFileSync("git", ["-C", repo, "show", `HEAD:${file}`], { maxBuffer: 256 * 1024 * 1024, windowsHide: true, stdio: ["ignore", "pipe", "pipe"] });
  writeFileSync(to, data); // exactly what is committed, not what is in the folder
}

git(out, "config", "core.autocrlf", "false");
git(out, "add", "-A");
if (!git(out, "status", "--porcelain")) {
  console.log("the public repository already has exactly these files; nothing to publish");
  process.exit(0);
}
// The public commit carries the last commit's first line, unless that line itself is on the block list.
const last = git(repo, "log", "-1", "--format=%s");
const subject = patterns.some((p) => p.test(last)) ? "Update" : last;
git(out, ...WHO, "commit", "-q", "-m", subject);
console.log(`committed in ${out}: ${subject}`);
let remote = "";
try {
  remote = git(out, "remote", "get-url", "origin");
} catch {
  // No public repository to push to yet.
}
if (!remote) {
  console.log("No remote yet. Create the public repository from that folder, then run this again to push.");
  process.exit(0);
}
git(out, "push", "-q", "origin", "main");
console.log(`pushed to ${remote}`);
