import { execFileSync } from "node:child_process";
import { copyFileSync, existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import type { Agent } from "./agent.ts";
import type { BrainMessage } from "./protocol.ts";
import { STUDIO_DIR, draftState, draftStatus, keepDraft, removeKept, resetDraft, setDraft, tellRooms } from "./rooms.ts";

// The room designer: the user says what room they want, and an agent writes it
// while they stand in it (docs/rooms-plan.md section 4).
//
// "Make a room" starts an agent named `room-maker` in its own copy of a small
// repository, the studio, which holds the format's description, a few example
// rooms and one file to write: room.json. That file is the draft (rooms.ts):
// every time the agent saves it, the brain checks it and a watching headset
// builds it. The agent needs no tools beyond reading and writing in its own
// folder, which the fixed rules already allow, so making a room asks the user
// for nothing.
//
// When the agent's turn ends and the draft is wrong (it never saved, the file
// was refused, or a headset could not run it), the brain tells it so in one
// short prompt, up to three times in a row; after that it is the user's turn.
//
// The agent never writes the library. Keeping a room, throwing the draft away
// and removing a kept room are the user's own presses.

export const MAKER = "room-maker";
const SOURCE = fileURLToPath(new URL("../rooms-studio", import.meta.url));
const EXAMPLES = fileURLToPath(new URL("../rooms", import.meta.url));
const MOST_ROUNDS = 3;
// The user chose Opus (2026-11-30): better-looking rooms matter more here than
// speed. It can be changed for one room from the room maker's card.
const MAKER_MODEL = "opus";

const BRIEF = `You design rooms inside Nthplace. The user is in a VR headset and sees your room around them as you write it. Your only job is to edit the file room.json in this folder. FORMAT.md describes every field and limit. Read FORMAT.md first, to the end: its last part says what makes a room beautiful, and the user judges the room by its looks.

Make a room that is unmistakably the place the user asked for, and looks like no other room. Decide first what this place is: what the user stands on, what surrounds them, where the light comes from, its colours, how far they can see. Then build it. You have full freedom inside the format: invent your own forms with mesh (any geometry, as data), tube (curves swept into tubes or ribbons) and terrain (land, valleys, canyons, dunes, mountains), give surfaces life with pattern and per-point colours, and choose the sky that fits: a gradient of your own colours, clouds, stars, plain darkness, or none for an enclosed place. The painted nebula, sun, planets and glass platform are for deep space only; do not use them unless the user asked for space.

The files in the examples folder show the file format only. Do not imitate them: never reuse their colours, layouts, sizes or ideas. Do not make a room that is mostly dark: what matters in it must be bright enough to see at a glance.

Save a small whole room within your first save (a background and a sky or the land), then add to it in small saves, one idea at a time, so the user watches it grow. Every save must be a whole, valid JSON file. If a save is refused you will be told why; fix it and save again.

Keep the space straight ahead of the user calm and dim: they read text there. Move things slowly. Never ask for flashing.

You cannot add models, pictures, shaders, sounds or anything else that FORMAT.md does not list. If the user asks for something you cannot do, say so in one line and offer the closest thing you can.

Do not run commands. Do not change any other file. Reply in a few short plain lines, with no markdown: it is read in a headset. End by asking what to change.

What the user asked for: `;

type Hooks = {
  agents: Map<string, Agent>;
  createAgent: (name: string, folder: string, ownCopy: boolean, chosen: Record<string, string>) => Agent;
  // Stops an agent and clears its copy away, as when the user removes one.
  removeAgent: (name: string) => void;
  tell: (message: string) => void;
};

let hooks: Hooks;
let rounds = 0; // how many times in a row the brain has sent the draft's problems back
let toldRevision = -1;

function git(folder: string, ...args: string[]): void {
  execFileSync("git", ["-C", folder, ...args], { windowsHide: true, stdio: "ignore" });
}

// The studio: a small repository of its own, made on first use and brought up
// to date each time (the format's description changes as the app grows).
export function prepareStudio(folder = STUDIO_DIR): void {
  mkdirSync(join(folder, "examples"), { recursive: true });
  if (!existsSync(join(folder, ".git"))) git(folder, "init", "-q");
  copyFileSync(join(SOURCE, "FORMAT.md"), join(folder, "FORMAT.md"));
  for (const name of readdirSync(EXAMPLES)) if (name.endsWith(".json")) copyFileSync(join(EXAMPLES, name), join(folder, "examples", name));
  // The file to write. An empty room, valid, so the first thing the user sees is a clean start.
  writeFileSync(join(folder, "room.json"), JSON.stringify({ format: 1, id: "new-room", name: "New room", background: [0.012, 0.014, 0.022] }, null, 1) + "\n");
  git(folder, "add", "-A");
  try {
    git(folder, "-c", "user.name=Nthplace", "-c", "user.email=nebula@nthplace.local", "commit", "-q", "-m", "The studio: format, examples and an empty room");
  } catch {
    // Nothing had changed since last time.
  }
}

// The user asks for a room, or says what to change in the one being made.
// Gives the reason if it cannot be done.
export function makeRoom(text: unknown): string | null {
  const words = typeof text === "string" ? text.trim().slice(0, 2000) : "";
  if (!words) return "say what room you want";
  const existing = hooks.agents.get(MAKER);
  rounds = 0;
  if (existing) {
    if (existing.state === "working" || existing.state === "needs_approval") return "the room maker is still working; wait for it, or throw the room away and start again";
    try {
      existing.prompt(words);
    } catch (e) {
      return e instanceof Error ? e.message : String(e);
    }
    return null;
  }
  let agent: Agent;
  try {
    prepareStudio();
    agent = hooks.createAgent(MAKER, STUDIO_DIR, true, { model: MAKER_MODEL, effort: "medium" });
  } catch (e) {
    return `the room maker could not be started: ${e instanceof Error ? e.message : e}`;
  }
  // Its copy may be one kept from an earlier room maker: give it today's format,
  // examples and an empty room, whatever it held.
  try {
    prepareStudio(agent.cwd);
  } catch {
    // Its copy is a worktree, where the commit at the end can fail; the files are what matter.
  }
  // Its own copy's room.json is the draft from now on.
  setDraft(join(agent.cwd, "room.json"), MAKER);
  tellRooms();
  toldRevision = -1;
  // It takes a moment to be ready for its first words.
  const first = BRIEF + words;
  let tries = 0;
  const send = () => {
    const now = hooks.agents.get(MAKER);
    if (!now) return;
    try {
      now.prompt(first);
    } catch {
      if (++tries < 80) setTimeout(send, 500);
      else hooks.tell("The room maker started but could not be given your words. Select it and type them.");
    }
  };
  setTimeout(send, 800);
  return null;
}

// Throws the room being made away: the agent, its copy and the draft.
export function discardRoom(): string | null {
  const maker = hooks.agents.get(MAKER);
  const had = maker !== undefined;
  if (maker) {
    // Its copy is cleared away with it, which is refused while it holds unsaved
    // work. The draft is that work, and throwing it away is what was asked.
    try {
      git(maker.cwd, "reset", "-q", "--hard");
      git(maker.cwd, "clean", "-fdq");
    } catch {
      // Left as it is; the next room maker starts from a clean room.json anyway.
    }
    hooks.removeAgent(MAKER);
  }
  resetDraft();
  rounds = 0;
  return had ? null : "no room is being made";
}

// The designer's turn has ended: if what it left is wrong, say so, briefly.
function afterTurn(): void {
  const agent = hooks.agents.get(MAKER);
  const state = draftState();
  if (!agent || state.agent !== MAKER) return;
  let problem = "";
  let own = "";
  try {
    own = readFileSync(state.file, "utf8");
  } catch {
    own = "";
  }
  const untouched = /"id":\s*"new-room"/.test(own);
  const status = draftStatus();
  if (!state.ok && state.revision > 0) problem = `room.json was refused, so the user still sees the room as it was before. Fix these and save again:\n- ${state.errors.slice(0, 8).join("\n- ")}`;
  else if (untouched) problem = "You have not saved a room yet: room.json is still the empty one you were given. Write your room into room.json now.";
  else if (status && status.revision === state.revision && (!status.ok || status.level > 0))
    problem = status.ok
      ? `The headset built your room but it ran too slowly (${status.fps} frames a second), so parts of it were switched off. Make it lighter: fewer triangles, particles or glowing shapes.`
      : `The headset could not show your room: ${status.problem}. Make it simpler and save again.`;
  if (!problem || state.revision === toldRevision) return;
  if (rounds >= MOST_ROUNDS) {
    hooks.tell(`The room maker has not got its room right after ${MOST_ROUNDS} tries. Tell it what to do, or throw the room away and start again.`);
    return;
  }
  rounds++;
  toldRevision = state.revision;
  try {
    agent.prompt(problem);
  } catch {
    // It is busy again already; the next turn's end looks again.
  }
}

export function startStudio(h: Hooks, taps: ((msg: BrainMessage) => void)[]): void {
  hooks = h;
  const before = new Map<string, string>();
  taps.push((msg) => {
    if (msg.type !== "state" || msg.agent !== MAKER) return;
    const was = before.get(MAKER);
    before.set(MAKER, msg.state);
    if ((msg.state === "done" || msg.state === "idle") && (was === "working" || was === "needs_approval")) {
      // After the draft's last save has been read (the watcher waits half a second, a headset a little longer).
      setTimeout(afterTurn, 2500);
    }
  });
  // A room maker left from before the brain restarted keeps its draft.
  const left = h.agents.get(MAKER);
  if (left) setDraft(join(left.cwd, "room.json"), MAKER);
}

// A viewer's message about making, keeping or removing rooms. True if it was one.
export function handleStudioMessage(msg: Record<string, unknown>, fail: (message: string) => void): boolean {
  if (msg.type === "make_room") {
    const problem = makeRoom(msg.text);
    if (problem) fail(problem);
    return true;
  }
  if (msg.type === "discard_room") {
    const problem = discardRoom();
    if (problem) fail(problem);
    return true;
  }
  if (msg.type === "keep_room") {
    const kept = keepDraft(msg.name, msg.replace === true);
    if (!kept.ok) fail(kept.problem);
    else hooks.tell(`The room is kept as "${kept.name}". It is in the Rooms list from now on.`);
    return true;
  }
  if (msg.type === "remove_room") {
    const problem = removeKept(msg.id);
    if (problem) fail(problem);
    return true;
  }
  return false;
}
