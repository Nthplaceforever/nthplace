// Run with:  npm test   (from the brain folder)
//
// New project (src/newproject.ts): the name and path checks, the choice of
// projects folder, the setting, and one real project made in a temporary folder.

import { execFileSync } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";

const base = mkdtempSync(join(tmpdir(), "nebula-newproject-"));
// The brain's folder for this test only. Must be set before the module is loaded.
const home = join(base, "brain-home");
process.env.NTHPLACE_HOME = home;
const { projectNameProblem, projectsFolderProblem, projectTarget, defaultProjectsFolder, createProject, listProjects } = await import("../src/newproject.ts");
const { cleanSettings, setSetting, resetSettings, listSettings, listTextSettings } = await import("../src/settings.ts");

let wrong = 0;
let total = 0;
function check(what, got, expected) {
  total++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}

const projects = join(base, "projects");
mkdirSync(join(projects, "taken"), { recursive: true });
writeFileSync(join(projects, "taken", "keep.txt"), "keep me");
writeFileSync(join(projects, "afile"), "a file");

// ---- good names ----
for (const name of ["a", "A1", "my project", "star-map", "web_app", "9lives", "console", "com10", "a".repeat(40)]) {
  check(`good name: ${name}`, projectNameProblem(name), null);
  check(`good path: ${name}`, projectTarget(projects, name), { path: join(projects, name) });
}

// ---- bad names and path tricks ----
const bad = [
  "", " ", "..", ".", "../a", "..\\a", "a/b", "a\\b", "/a", "\\a", "\\\\server\\share", "C:x", "C:\\x", "a:b", "a.", "a ", " a", "a.b", ".git",
  "-rf", "_a", "a\n", "a\0b", "a\tb", "a*", "a?", "a|b", "a\"b", "a;b", "a&b", "$(x)", "%TEMP%", "~", "caf\u00e9", "a".repeat(41),
  "CON", "con", "PRN", "AUX", "NUL", "nul", "COM1", "com9", "COM0", "LPT1", "lpt9", "CON.txt", 7, null, undefined, ["a"],
];
for (const name of bad) {
  check(`bad name: ${JSON.stringify(name)}`, typeof projectNameProblem(name), "string");
  check(`bad name gives no path: ${JSON.stringify(name)}`, "problem" in projectTarget(projects, name), true);
}

// ---- the projects folder and what is already there ----
check("an existing folder is refused", "problem" in projectTarget(projects, "taken"), true);
check("an existing file is refused", "problem" in projectTarget(projects, "afile"), true);
if (process.platform === "win32") check("an existing folder in another case is refused", "problem" in projectTarget(projects, "TAKEN"), true);
check("a refused folder is untouched", readdirSync(join(projects, "taken")), ["keep.txt"]);
const later = join(base, "not", "yet");
check("a projects folder that does not exist yet", projectTarget(later, "first"), { path: join(later, "first") });
check("checking makes nothing", existsSync(join(base, "not")), false);
check("a relative projects folder is refused", "problem" in projectTarget("projects", "a"), true);
check("an empty projects folder is refused", "problem" in projectTarget("", "a"), true);
check("inside Nthplace's own folder is refused", "problem" in projectTarget(home, "a"), true);
check("deeper inside Nthplace's own folder is refused", "problem" in projectTarget(join(home, "work", "x"), "a"), true);
check("full path accepted", projectsFolderProblem(projects), null);
if (process.platform === "win32") {
  check("drive-relative refused", typeof projectsFolderProblem("C:projects"), "string");
  check("rooted without a drive refused", typeof projectsFolderProblem("\\projects"), "string");
  check("network share refused", typeof projectsFolderProblem("\\\\server\\share"), "string");
}

// ---- the default folder ----
const at = (...parts) => ({ path: join(base, ...parts) });
check("the folder with the most projects", defaultProjectsFolder([at("one", "a"), at("two", "b"), at("two", "c")], base), join(base, "two"));
check("equals: the first listed", defaultProjectsFolder([at("one", "a"), at("two", "b")], base), join(base, "one"));
check("no projects: <home>/Projects", defaultProjectsFolder([], base), join(base, "Projects"));
check("workers' folders never chosen", defaultProjectsFolder([{ path: join(home, "work", "a") }], base), join(base, "Projects"));

// ---- the setting ----
const values = cleanSettings(null);
check("unset to start with", values.projectsFolder, "");
check("setting it", [setSetting(values, "projectsFolder", `  ${projects}  `), values.projectsFolder], [true, projects]);
check("kept through a save", cleanSettings(JSON.parse(JSON.stringify(values))).projectsFolder, projects);
let refused = 0;
for (const value of ["relative/folder", 5, null]) {
  try { setSetting(values, "projectsFolder", value); } catch { refused++; }
}
check("bad values refused", [refused, values.projectsFolder], [3, projects]);
check("a saved bad value is dropped", cleanSettings({ projectsFolder: "..\\x" }).projectsFolder, "");
resetSettings(values);
check("reset leaves it", values.projectsFolder, projects);
check("it is not a slider", listSettings(values).some((s) => s.key === "projectsFolder"), false);
check("listed in words", listTextSettings(values).map((s) => [s.key, s.value]), [["projectsFolder", projects]]);
check("unset again", [setSetting(values, "projectsFolder", ""), values.projectsFolder], [true, ""]);

// ---- a real project, in a folder that does not exist yet ----
const made = createProject(later, "Star map");
check("created", made, { path: join(later, "Star map") });
const path = join(later, "Star map");
const git = (...args) => execFileSync("git", ["-C", path, ...args], { encoding: "utf8" }).trim();
check("README has the name", readFileSync(join(path, "README.md"), "utf8"), "# Star map\n");
check("one commit", git("rev-list", "--count", "HEAD"), "1");
check("the commit holds the README", git("ls-tree", "--name-only", "HEAD"), "README.md");
check("nothing left uncommitted", git("status", "--porcelain"), "");
check("it is its own repository", dirname(join(path, git("rev-parse", "--git-dir"))), path);
check("asking again is refused", "problem" in createProject(later, "Star map"), true);
check("and changes nothing", git("rev-list", "--count", "HEAD"), "1");
check("creating over a folder is refused", "problem" in createProject(projects, "taken"), true);
check("a bad name creates nothing", ["problem" in createProject(later, "..\\out"), readdirSync(later)], [true, ["Star map"]]);
createProject(later, "second");
check("new projects are listed first, newest first", listProjects([projects], later).slice(0, 2).map((f) => f.name), ["second", "Star map"]);

rmSync(base, { recursive: true, force: true });
console.log(`${total - wrong} of ${total} new project checks passed`);
if (wrong) process.exit(1);
