import { execFileSync } from "node:child_process";
import { existsSync, lstatSync, mkdirSync, readdirSync, rmdirSync, rmSync, symlinkSync } from "node:fs";
import { join, resolve, sep } from "node:path";
import { DIR } from "./store.ts";

// A worker's own copy of a repository, so several agents can change the same
// project without overwriting each other.
//
// It is a git worktree: a second folder holding the same repository, on its
// own branch (agent/<name>). The copies live in ~/.nthplace/work/<name>. Work in
// a copy reaches the main code only when its branch is merged, which is a
// decision for the user.

const WORK = join(DIR, "work");

export type Workspace = {
  folder: string; // where the worker works
  home: string; // the repository it was copied from
  branch: string;
};

function git(folder: string, args: string[]): string {
  return execFileSync("git", ["-C", folder, ...args], { encoding: "utf8", timeout: 20000, windowsHide: true, stdio: ["ignore", "pipe", "pipe"] }).trim();
}

function tryGit(folder: string, args: string[]): string | null {
  try {
    return git(folder, args);
  } catch {
    return null;
  }
}

// Gives the named agent its own copy of the repository that contains `folder`,
// making it if needed. Throws with a message fit to show the user.
export function makeWorkspace(name: string, folder: string): Workspace {
  const home = tryGit(folder, ["rev-parse", "--show-toplevel"]);
  if (!home) throw new Error(`${folder} is not inside a git repository, so it cannot be copied for a worker`);
  const top = resolve(home);
  const target = join(WORK, name);
  const branch = `agent/${name}`;

  if (!existsSync(join(target, ".git"))) {
    mkdirSync(WORK, { recursive: true });
    try {
      // -B: start the branch from the current main code, even if it existed before.
      git(top, ["worktree", "add", "-B", branch, target, "HEAD"]);
    } catch (e) {
      const detail = e instanceof Error ? e.message.split("\n").filter((l) => /fatal|error/.test(l)).join(" ") : String(e);
      throw new Error(`could not make a copy for ${name}: ${detail || "git worktree failed"}`);
    }
    linkInstalledPackages(top, target);
  }
  return { folder: target, home: top, branch };
}

// Installed packages are not in git, so a fresh copy has none and could not
// even type-check. Point the copy at the ones already installed.
function linkInstalledPackages(home: string, target: string): void {
  const candidates = ["node_modules"];
  try {
    for (const entry of readdirSync(home, { withFileTypes: true })) {
      if (entry.isDirectory() && !entry.name.startsWith(".")) candidates.push(join(entry.name, "node_modules"));
    }
  } catch {
    return;
  }
  for (const relative of candidates) {
    const from = join(home, relative);
    const to = join(target, relative);
    if (!existsSync(from) || existsSync(to) || !existsSync(join(to, ".."))) continue;
    // Only where git ignores the folder; otherwise the link itself would be committed.
    if (tryGit(home, ["check-ignore", "-q", relative.replace(/\\/g, "/")]) === null) continue;
    try {
      symlinkSync(from, to, "junction");
    } catch {
      // The worker can still work; it just cannot run tools that need them.
    }
  }
}

// Takes the links to installed packages back out of a copy. Only the links are
// removed, never the packages they point to. This must happen before git clears
// the copy away, so nothing can follow a link into the real project.
function unlinkInstalledPackages(target: string): void {
  const candidates = ["node_modules"];
  try {
    for (const entry of readdirSync(target, { withFileTypes: true })) {
      if (entry.isDirectory() && !entry.name.startsWith(".")) candidates.push(join(entry.name, "node_modules"));
    }
  } catch {
    return;
  }
  for (const relative of candidates) {
    const link = join(target, relative);
    try {
      if (lstatSync(link).isSymbolicLink()) rmdirSync(link);
    } catch {
      // Not there, or not a link: leave it alone.
    }
  }
}

// The workspace a folder belongs to, if it is one of the copies made here.
export function workspaceOf(folder: string): Workspace | null {
  const path = resolve(folder);
  if (!path.toLowerCase().startsWith((WORK + sep).toLowerCase())) return null;
  const common = tryGit(path, ["rev-parse", "--path-format=absolute", "--git-common-dir"]);
  const branch = tryGit(path, ["branch", "--show-current"]);
  if (!common || !branch) return null;
  return { folder: path, home: resolve(common, ".."), branch };
}

export type WorkspaceState = {
  uncommitted: string[]; // "status --short" lines
  ahead: string[]; // commits on the branch that the main code does not have
  files: string[]; // files those commits change
};

export function workspaceState(ws: Workspace): WorkspaceState {
  const lines = (text: string | null) => (text ? text.split("\n").filter(Boolean) : []);
  return {
    uncommitted: lines(tryGit(ws.folder, ["status", "--short"])),
    ahead: lines(tryGit(ws.home, ["log", "--format=%h %s", `HEAD..${ws.branch}`])),
    files: lines(tryGit(ws.home, ["diff", "--name-only", `HEAD...${ws.branch}`])),
  };
}

// Removes a copy when nothing would be lost: no uncommitted changes and every
// commit already merged. Otherwise it is kept and the reason returned.
export function removeWorkspace(ws: Workspace): { removed: boolean; reason?: string } {
  const state = workspaceState(ws);
  if (state.uncommitted.length) return { removed: false, reason: `it has ${state.uncommitted.length} uncommitted change(s)` };
  if (state.ahead.length) return { removed: false, reason: `it has ${state.ahead.length} commit(s) not merged into the main code` };
  unlinkInstalledPackages(ws.folder);
  const done = tryGit(ws.home, ["worktree", "remove", ws.folder]) !== null;
  // git can clear the copy's files and forget the copy, yet fail to delete the
  // emptied folder because the agent's program has not let go of it. So ask git
  // whether it still knows the copy, rather than trusting the failure.
  const known = (tryGit(ws.home, ["worktree", "list", "--porcelain"]) ?? "").replace(/\\/g, "/").toLowerCase();
  if (!done && known.includes(ws.folder.replace(/\\/g, "/").toLowerCase())) return { removed: false, reason: "the folder is still in use" };
  try {
    rmSync(ws.folder, { recursive: true, force: true }); // what is left is an empty shell
  } catch {
    // Still held open; it is empty and harmless, and is reused if the agent returns.
  }
  tryGit(ws.home, ["worktree", "prune"]);
  tryGit(ws.home, ["branch", "-d", ws.branch]);
  return { removed: true };
}
