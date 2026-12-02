import { existsSync, readdirSync, statSync } from "node:fs";
import { homedir } from "node:os";
import { basename, dirname, join, resolve } from "node:path";

// Finds the project folders on this PC, so nobody has to type a path in a
// headset. A "project" is a folder that is a git repository. It looks in the
// usual places (the home folder, Desktop, Documents, Projects, source\repos and
// the like), a few levels deep, and lists the most recently used first.
//
// It only reads folder names and dates. It opens no files.

export type Folder = {
  path: string;
  name: string;
  where: string; // the folder it sits in, for telling two projects of the same name apart
  modified: number; // milliseconds since 1970; when the project last changed
  inUse: boolean; // an agent is working there now
};

const PLACES = ["", "Desktop", "Documents", "Projects", "projects", "source/repos", "repos", "dev", "code", "src", "work", "git", "OneDrive/Desktop", "OneDrive/Documents"];
const SKIP = new Set(["node_modules", "appdata", "library", "temp", "tmp", "venv", "dist", "build", "bin", "obj", "windows", "program files", "program files (x86)", "$recycle.bin", "application data", "local settings", "my music", "my pictures", "my videos", "music", "pictures", "videos", "downloads", "saved games", "searches", "links", "contacts", "favorites", "3d objects"]);
const MAX_DEPTH = 3;
const MAX_VISITED = 5000;
const MAX_MS = 2000;
const MAX_RESULTS = 60;

function isRepo(folder: string): boolean {
  return existsSync(join(folder, ".git"));
}

// A second working copy of a repository (a git worktree) has a ".git" file
// rather than a folder. Those are left out: they are copies, not projects.
function isCopy(folder: string): boolean {
  try {
    return statSync(join(folder, ".git")).isFile();
  } catch {
    return false;
  }
}

// When the project last changed: git's own index is touched on every change that is staged or committed.
function lastUsed(folder: string): number {
  let newest = 0;
  for (const marker of [join(folder, ".git", "index"), join(folder, ".git", "HEAD"), folder]) {
    try {
      newest = Math.max(newest, statSync(marker).mtimeMs);
    } catch {
      // Not there; try the next.
    }
  }
  return newest;
}

// `also`: more places to look, such as the folder new projects are made in.
export function findFolders(inUse: string[] = [], also: string[] = []): Folder[] {
  const home = homedir();
  const started = Date.now();
  const found = new Map<string, Folder>();
  const using = new Set(inUse.map((p) => resolve(p).toLowerCase()));
  let visited = 0;

  const add = (folder: string) => {
    const path = resolve(folder);
    const key = path.toLowerCase();
    if (found.has(key)) return;
    found.set(key, { path, name: basename(path), where: dirname(path), modified: lastUsed(path), inUse: using.has(key) });
  };

  const walk = (folder: string, depth: number) => {
    if (visited++ > MAX_VISITED || Date.now() - started > MAX_MS) return;
    if (isRepo(folder)) return void (isCopy(folder) || add(folder)); // a project; do not look inside it for more
    if (depth >= MAX_DEPTH) return;
    let entries;
    try {
      entries = readdirSync(folder, { withFileTypes: true });
    } catch {
      return; // not readable
    }
    for (const entry of entries) {
      if (!entry.isDirectory() || entry.name.startsWith(".") || SKIP.has(entry.name.toLowerCase())) continue;
      walk(join(folder, entry.name), depth + 1);
    }
  };

  for (const place of PLACES) {
    const root = join(home, place);
    if (existsSync(root)) walk(root, place === "" ? 1 : 0); // the home folder itself is searched one level less deep
  }
  for (const root of also) if (existsSync(root)) walk(root, 0);
  // Folders agents are already working in are always offered, repository or not.
  for (const path of inUse) if (existsSync(path)) add(path);

  return [...found.values()]
    .filter((f) => ![".nthplace", ".orrery"].some((name) => f.path.toLowerCase().includes(join(name, "work").toLowerCase()))) // workers' copies are not projects (the settings folder has either name)
    .sort((a, b) => Number(b.inUse) - Number(a.inUse) || b.modified - a.modified)
    .slice(0, MAX_RESULTS);
}
