import { execFile } from "node:child_process";
import type { Agent } from "./agent.ts";
import { workspaceState } from "./workspace.ts";

// Plain-text answers to "what is going on?", shown in the headset's menus.
//
//   board     every agent: its state, what it was last asked, and the files it
//             has written to; plus files that more than one agent has touched,
//             which is where they are likely to overwrite each other.
//   changes   what is uncommitted in one agent's folder, from git.
//
// Both only read. Nothing here changes a file or runs anything but git.

export type Report = { kind: string; title: string; text: string };

const WRITES = /^(Write|Edit|MultiEdit|NotebookEdit|Create|Delete)\s+(.+)$/;

function oneLine(text: string, max: number): string {
  const flat = text.replace(/\s+/g, " ").trim();
  return flat.length > max ? flat.slice(0, max - 3) + "..." : flat;
}

export function boardReport(agents: Map<string, Agent>): Report {
  const lines: string[] = [];
  const touchedBy = new Map<string, Set<string>>();

  for (const agent of agents.values()) {
    const snapshot = agent.snapshot();
    const prompts = snapshot.output.filter((e) => e.kind === "user");
    const files: string[] = [];
    for (const entry of snapshot.output) {
      if (entry.kind !== "tool" || !entry.title) continue;
      const match = WRITES.exec(entry.title);
      if (!match) continue;
      const file = match[2]!.trim().replace(/\\/g, "/");
      if (!files.includes(file)) files.push(file);
      if (!touchedBy.has(file)) touchedBy.set(file, new Set());
      touchedBy.get(file)!.add(snapshot.name);
    }

    const waiting = snapshot.approvals.length ? `   WAITING FOR YOU: ${oneLine(snapshot.approvals[0]!.title, 50)}` : "";
    lines.push(`${snapshot.name}   ${snapshot.state.replace("_", " ")}${waiting}`);
    lines.push(`   asked: ${prompts.length ? oneLine(prompts[prompts.length - 1]!.text, 78) : "nothing yet"}`);
    if (files.length) lines.push(`   wrote: ${files.slice(-5).map((f) => f.split("/").pop()).join(", ")}${files.length > 5 ? ` (+${files.length - 5} more)` : ""}`);
    if (agent.workspace) {
      const state = workspaceState(agent.workspace);
      lines.push(`   own copy on ${agent.workspace.branch}: ${state.ahead.length} commit(s) not merged, ${state.uncommitted.length} uncommitted change(s)`);
    }
    lines.push("");
  }

  const shared = [...touchedBy.entries()].filter(([, who]) => who.size > 1);
  if (shared.length) {
    lines.push("Touched by more than one agent:");
    for (const [file, who] of shared) lines.push(`   ${file.split("/").pop()}   (${[...who].join(", ")})`);
  } else if (agents.size > 1) {
    lines.push("No file has been written by more than one agent.");
  }
  if (agents.size === 0) lines.push("There are no agents.");
  return { kind: "board", title: "Work board", text: lines.join("\n") };
}

function git(cwd: string, args: string[]): Promise<string> {
  return new Promise((resolve) => {
    execFile("git", ["-C", cwd, ...args], { timeout: 6000, maxBuffer: 256 * 1024, windowsHide: true }, (error, stdout) => {
      resolve(error ? "" : stdout);
    });
  });
}

export async function changesReport(agent: Agent): Promise<Report> {
  const title = `Changes in ${agent.name}'s folder`;
  const inside = (await git(agent.cwd, ["rev-parse", "--is-inside-work-tree"])).trim();
  if (inside !== "true") return { kind: "changes", title, text: `${agent.cwd}\n\nThis folder is not a git repository, so there is nothing to compare against.` };

  const status = (await git(agent.cwd, ["status", "--short"])).trimEnd();
  const stat = (await git(agent.cwd, ["diff", "--stat", "HEAD"])).trimEnd();
  const recent = (await git(agent.cwd, ["log", "--format=%h %ar: %s", "-6"])).trimEnd();

  const lines = [agent.cwd, ""];
  if (agent.workspace) {
    const state = workspaceState(agent.workspace);
    lines.push(`This is ${agent.name}'s own copy, on branch ${agent.workspace.branch}.`);
    if (state.ahead.length) {
      lines.push("", "Committed here, not yet in the main code:", ...state.ahead.map((l) => "   " + oneLine(l, 84)), "", "Files those commits change:", ...state.files.map((f) => "   " + f));
    } else {
      lines.push("Nothing committed here that the main code lacks.");
    }
    lines.push("");
  }
  if (status) {
    lines.push("Not committed yet:", ...status.split("\n").map((l) => "   " + l), "");
    if (stat) lines.push("Size of those changes:", ...stat.split("\n").map((l) => "  " + l), "");
  } else {
    lines.push("Everything is committed.", "");
  }
  if (recent) lines.push("Latest commits:", ...recent.split("\n").map((l) => "   " + oneLine(l, 84)));
  if (!agent.workspace) lines.push("", "Agents sharing this folder share these changes; git cannot say which agent made which.");
  return { kind: "changes", title, text: lines.join("\n") };
}
