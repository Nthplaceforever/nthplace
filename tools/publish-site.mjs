// Puts the website on GitHub Pages.
//
//   node tools/publish-site.mjs                the site, served at the GitHub address
//   node tools/publish-site.mjs --domain       the same, and tells GitHub the site lives at nthplace.com
//                                              (only once the domain's DNS points at GitHub)
//
// It builds site/ for https://nthplace.com (site/build.mjs), then commits the
// result to the `gh-pages` branch of the public repository, from a folder of
// its own (~/.nthplace/public-site), under the project's name. Like
// tools/publish.mjs it publishes only what is committed on main and checks the
// text against ~/.nthplace/publish-block.txt first.
import { execFileSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const repo = join(dirname(fileURLToPath(import.meta.url)), "..");
const home = process.env.NTHPLACE_HOME || process.env.ORRERY_HOME || (!existsSync(join(homedir(), ".nthplace")) && existsSync(join(homedir(), ".orrery")) ? join(homedir(), ".orrery") : join(homedir(), ".nthplace"));
const out = join(home, "public-site");
const REMOTE = "https://github.com/Nthplaceforever/nthplace.git";
const DOMAIN = "nthplace.com";
const WHO = ["-c", "user.name=Nthplace", "-c", "user.email=noreply@nthplace.com", "-c", "commit.gpgsign=false"];
const withDomain = process.argv.includes("--domain");
const git = (cwd, ...args) => execFileSync("git", ["-C", cwd, ...args], { encoding: "utf8", maxBuffer: 64 * 1024 * 1024, windowsHide: true, stdio: ["ignore", "pipe", "pipe"] }).trim();

if (git(repo, "status", "--porcelain", "--", "site")) {
  console.error("Nothing published: site/ has changes that are not committed.");
  process.exit(1);
}
const blockFile = join(home, "publish-block.txt");
if (!existsSync(blockFile)) {
  console.error(`Nothing published: ${blockFile} is missing.`);
  process.exit(1);
}
const patterns = readFileSync(blockFile, "utf8").split(/\r?\n/).map((l) => l.trim()).filter((l) => l && !l.startsWith("#")).map((l) => new RegExp(l, "i"));

execFileSync(process.execPath, [join(repo, "site", "build.mjs"), "https://" + DOMAIN], { stdio: "inherit" });
// The guides (site/guides), after the home page: they add themselves to its sitemap and llms.txt.
execFileSync(process.execPath, [join(repo, "site", "guides", "build-guides.mjs"), "https://" + DOMAIN], { stdio: "inherit" });
// The demo at /try (site/try): the real dashboard with a brain played inside the page.
execFileSync(process.execPath, [join(repo, "site", "try", "build-try.mjs"), "https://" + DOMAIN], { stdio: "inherit" });
// The IndexNow key file (tools/indexnow.mjs), served at the site's root as search engines expect.
for (const name of existsSync(join(repo, "site", "indexnow")) ? readdirSync(join(repo, "site", "indexnow")) : []) {
  if (/^[a-f0-9]{32}\.txt$/.test(name)) cpSync(join(repo, "site", "indexnow", name), join(repo, "site", "dist", name));
}
const dist = join(repo, "site", "dist");
const found = [];
const walk = (dir) => {
  for (const name of readdirSync(dir)) {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) { walk(path); continue; }
    const data = readFileSync(path);
    if (data.subarray(0, 8000).includes(0)) continue;
    for (const pattern of patterns) if (pattern.test(data.toString("utf8"))) found.push(`${path}: matches ${pattern}`);
  }
};
walk(dist);
if (found.length) {
  console.error("Nothing published:\n" + found.map((l) => "  " + l).join("\n"));
  process.exit(1);
}

mkdirSync(out, { recursive: true });
if (!existsSync(join(out, ".git"))) {
  git(out, "init", "-q", "-b", "gh-pages");
  git(out, "remote", "add", "origin", REMOTE);
}
git(out, "config", "core.autocrlf", "false");
for (const entry of readdirSync(out)) if (entry !== ".git") rmSync(join(out, entry), { recursive: true, force: true });
cpSync(dist, out, { recursive: true });
writeFileSync(join(out, ".nojekyll"), "");
if (withDomain) writeFileSync(join(out, "CNAME"), DOMAIN + "\n");
git(out, "add", "-A");
if (!git(out, "status", "--porcelain")) {
  console.log("the site is already published as it is");
  process.exit(0);
}
git(out, ...WHO, "commit", "-q", "-m", "The website");
git(out, "push", "-q", "-f", "origin", "gh-pages");
console.log(`pushed the site to the gh-pages branch${withDomain ? " for " + DOMAIN : ""}`);
