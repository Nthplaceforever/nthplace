import { execFileSync } from "node:child_process";
import { lstatSync, mkdirSync, realpathSync, writeFileSync } from "node:fs";
import { homedir } from "node:os";
import { basename, dirname, join, resolve, sep } from "node:path";
import { findFolders, type Folder } from "./folders.ts";
import { DIR } from "./store.ts";

// Makes a brand-new, empty project: a folder in the projects folder with a git
// repository, a one-line README and a first commit (a worker's copy needs a
// commit to start from).
//
// This is the one thing the brain writes outside its own folder and the agents'
// copies, so the checks are strict. Nothing here overwrites or deletes: if
// anything is already there, or something fails half way, it is left as it is.
//
// Only a viewer can ask for this (the "new_project" message in server.ts).
// Nothing an agent writes reaches it, the guide's and a lead's "@" lines
// included: an agent changes things only through requests that are checked and
// can be refused, and a folder made on its word would skip all of that.

// Names Windows keeps for devices, with or without anything after them.
const RESERVED = /^(con|prn|aux|nul|com[0-9]|lpt[0-9])$/i;
const NAME = /^[A-Za-z0-9][A-Za-z0-9 _-]{0,39}$/;

// What is wrong with a project's name, in plain words, or null if it is fine.
export function projectNameProblem(name: unknown): string | null {
  if (typeof name !== "string" || !name) return "Give the project a name.";
  if (name.length > 40) return "That name is too long. Use 40 characters or fewer.";
  if (!NAME.test(name)) return "Use letters, digits, spaces, - and _ only, starting with a letter or digit.";
  if (name.endsWith(" ") || name.endsWith(".")) return "The name cannot end with a space or a dot.";
  if (RESERVED.test(name)) return `Windows keeps the name ${name} for itself. Choose another.`;
  return null;
}

const fold = (path: string) => (process.platform === "win32" ? path.toLowerCase() : path);

function isInside(path: string, folder: string): boolean {
  const a = fold(resolve(path));
  const b = fold(resolve(folder));
  return a === b || a.startsWith(b.endsWith(sep) ? b : b + sep);
}

// Whether anything at all is at this path, a broken link included.
function taken(path: string): boolean {
  try {
    lstatSync(path);
    return true;
  } catch (e) {
    if ((e as NodeJS.ErrnoException).code === "ENOENT") return false;
    return true; // cannot tell, so do not touch it
  }
}

// Where the path really leads, following links in whatever part of it exists.
function real(path: string): string {
  try {
    return realpathSync(path);
  } catch {
    const parent = dirname(path);
    return parent === path ? path : join(real(parent), basename(path));
  }
}

// What is wrong with a projects folder, or null. It must be a full path on this
// PC: a relative one would depend on where the brain happened to be started.
export function projectsFolderProblem(folder: string): string | null {
  if (folder.length > 200) return "The projects folder's path is too long.";
  if (/[\x00-\x1f"<>|?*]/.test(folder)) return "The projects folder's path has a character a folder cannot have.";
  const full = process.platform === "win32" ? /^[A-Za-z]:[\\/]/.test(folder) : folder.startsWith("/");
  if (!full) return process.platform === "win32" ? "Give the projects folder as a full path, such as C:\\Users\\you\\Projects." : "Give the projects folder as a full path.";
  return null;
}

// Where a project of this name would go, or why it cannot be made.
export function projectTarget(folder: string, name: unknown): { path: string } | { problem: string } {
  const bad = projectNameProblem(name) ?? projectsFolderProblem(folder);
  if (bad) return { problem: bad };
  const parent = resolve(folder);
  const path = resolve(parent, name as string);
  // The name rules already rule this out; it is checked again on the result.
  if (fold(dirname(path)) !== fold(parent) || basename(path) !== name) return { problem: "That name would put the project outside the projects folder." };
  if (isInside(real(path), real(DIR))) return { problem: "The projects folder is inside Nthplace's own folder. Choose another in Settings." };
  if (taken(path)) return { problem: `There is already something called ${name as string} in ${parent}.` };
  return { path };
}

// The folder that holds the most projects, or <home>/Projects when there are none.
export function defaultProjectsFolder(found: Pick<Folder, "path">[] = findFolders(), home = homedir()): string {
  const counts = new Map<string, { path: string; count: number }>();
  for (const project of found) {
    const parent = dirname(resolve(project.path));
    const entry = counts.get(fold(parent)) ?? { path: parent, count: 0 };
    entry.count++;
    counts.set(fold(parent), entry);
  }
  let best: { path: string; count: number } | null = null;
  // The first of two equals wins: the list is most recently used first.
  for (const entry of counts.values()) {
    if (isInside(entry.path, DIR) || projectsFolderProblem(entry.path)) continue;
    if (!best || entry.count > best.count) best = entry;
  }
  return best ? best.path : join(home, "Projects");
}

// git is always run with a list of arguments, never through a shell.
function git(folder: string, args: string[]): string {
  const env = { ...process.env };
  // Left over from whatever started the brain, these would point git elsewhere.
  delete env.GIT_DIR;
  delete env.GIT_WORK_TREE;
  delete env.GIT_INDEX_FILE;
  return execFileSync("git", ["-C", folder, ...args], { env, encoding: "utf8", timeout: 20000, windowsHide: true, stdio: ["ignore", "pipe", "pipe"] }).trim();
}

function configured(folder: string, key: string): boolean {
  try {
    return git(folder, ["config", key]) !== "";
  } catch {
    return false;
  }
}

// Projects made since the brain started, newest first; the list of projects
// shows these ahead of everything else.
const made: string[] = [];

export function createProject(folder: string, name: unknown): { path: string } | { problem: string } {
  const target = projectTarget(folder, name);
  if ("problem" in target) return target;
  const { path } = target;
  try {
    mkdirSync(dirname(path), { recursive: true });
    mkdirSync(path); // not recursive: fails if it appeared meanwhile
  } catch (e) {
    return { problem: `Could not make the folder ${path} (${(e as NodeJS.ErrnoException).code ?? "unknown reason"}).` };
  }
  try {
    writeFileSync(join(path, "README.md"), `# ${name as string}\n`, { flag: "wx" });
    git(path, ["init"]);
    git(path, ["add", "--", "README.md"]);
    // A PC where git was never told who the user is cannot commit without this.
    const who: string[] = [];
    if (!configured(path, "user.name")) who.push("-c", "user.name=Nthplace");
    if (!configured(path, "user.email")) who.push("-c", "user.email=nebula@localhost");
    git(path, [...who, "commit", "-m", "Start the project"]);
  } catch (e) {
    const error = e as Error & { stderr?: string };
    const why = String(error.stderr || error.message).split("\n").find((line) => line.trim()) ?? "git failed";
    return { problem: `Made ${path} but could not finish setting it up: ${why.trim().slice(0, 160)} The folder is left as it is.` };
  }
  made.unshift(path);
  return { path };
}

// The projects to offer: new ones first, then everything folders.ts finds,
// looking in the user's chosen projects folder too.
export function listProjects(inUse: string[], projectsFolder: string): Folder[] {
  const found = findFolders(inUse, projectsFolder ? [projectsFolder] : []);
  const first: Folder[] = [];
  for (const path of made) {
    if (!taken(path)) continue; // the user has since removed or renamed it
    const at = found.findIndex((f) => fold(f.path) === fold(path));
    const using = inUse.some((p) => fold(resolve(p)) === fold(path));
    first.push(at >= 0 ? found.splice(at, 1)[0]! : { path, name: basename(path), where: dirname(path), modified: Date.now(), inUse: using });
  }
  return [...first, ...found];
}
