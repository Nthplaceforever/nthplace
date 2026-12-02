// The wire contract between the brain and its viewers (web dashboard, headset).
// Human-readable version: /docs/protocol.md. Change both together.

export const PROTOCOL = 1;

export type AgentState = "idle" | "working" | "needs_approval" | "error" | "done";

// Which agent program runs the agent: Claude Code, Gemini CLI, or Kiro CLI
// (Amazon's, which can run Amazon's Ergo model). See agent.ts for how each starts.
export type AgentKind = "claude" | "gemini" | "kiro";
export const AGENT_KINDS: readonly AgentKind[] = ["claude", "gemini", "kiro"];

export type ApprovalOption = {
  optionId: string;
  name: string;
  kind: "allow_once" | "allow_always" | "reject_once" | "reject_always";
};

export type Approval = {
  id: string;
  toolCallId: string;
  title: string;
  toolKind: string | null;
  input: string | null;
  options: ApprovalOption[];
};

export type OutputKind = "user" | "agent" | "thought" | "tool" | "system";

export type OutputEntry = {
  id: number;
  kind: OutputKind;
  text: string;
  title?: string;
  status?: string;
};

// One thing about an agent's session the user can choose, such as its model.
// `label` is the text to show for the current value.
export type AgentOption = {
  id: string;
  name: string;
  value: string;
  label: string;
  choices: { value: string; name: string; description: string }[];
};

export type AgentSnapshot = {
  name: string;
  kind: AgentKind;
  cwd: string;
  state: AgentState;
  detail: string | null;
  approvals: Approval[];
  output: OutputEntry[];
  options: AgentOption[];
  // Set when the agent works in its own copy of a repository (see workspace.ts).
  home?: string; // the repository it was copied from
  branch?: string; // the branch its work is on
};

// One shared setting: a number with a range. The list of them is defined in
// settings.ts; viewers draw their controls from what the brain sends.
export type Setting = {
  key: string;
  group: string;
  label: string;
  unit: string;
  min: number;
  max: number;
  step: number;
  value: number;
};

// A shared setting in words. Only a viewer on this PC may change one.
export type TextSetting = {
  key: string;
  group: string;
  label: string;
  hint: string; // what leaving it empty means
  value: string;
};

// A package: what the lead wants merged into the main code and run there.
export type PackageInfo = {
  id: string;
  lead: string;
  notes: string; // the lead's patch notes
  // diff: the actual line changes the branch makes, cut short if very long.
  merges: { worker: string; branch: string; commits: string[]; files: string[]; diff: string }[];
  commands: string[]; // run in the main code after merging
  state: "waiting" | "working" | "done" | "failed" | "rejected";
  result: string;
};

// Brain -> viewer
export type BrainMessage =
  | { type: "snapshot"; protocol: number; agents: AgentSnapshot[] }
  | { type: "settings"; settings: Setting[]; texts: TextSetting[] }
  // The answer to "new_project", sent only to the viewer that asked: the new
  // folder's path, or why it was not made.
  | { type: "project"; ok: boolean; name: string; path: string; message: string }
  | {
      type: "state";
      agent: string;
      state: AgentState;
      detail: string | null;
      approvals: Approval[];
      ts: number;
    }
  | {
      type: "output";
      agent: string;
      entryId: number;
      kind: OutputKind;
      text?: string;
      title?: string;
      status?: string;
    }
  | { type: "options"; agent: string; options: AgentOption[] }
  | { type: "error"; message: string; agent?: string }
  // Where a paired headset can reach this PC from outside the home network.
  | { type: "relay"; url: string }
  // Who leads and who works for whom. "teams" is every team. "lead" and
  // "workers" repeat one of them, for viewers that know only one: the team an
  // event concerns, otherwise the first ("" and [] when there is none). With
  // "event", something that just happened and can be shown: a task handed out
  // ("task", from, to, text) or a worker's request cleared or refused
  // ("cleared" / "refused", agent, by).
  | { type: "team"; lead: string; workers: string[]; teams: { lead: string; workers: string[] }[]; event?: string; from?: string; to?: string; agent?: string; by?: string; text?: string }
  // Everything that needs the user, bundled by one lead for one answer. Each
  // lead may have one waiting, so there can be several: tell them apart by id.
  | { type: "package"; package: PackageInfo }
  // The review queue (review.ts): everything waiting for the user, as cards to
  // go through one at a time. Sent only to the viewer that asked with "review".
  // A card is a request (one agent asking one thing), a worker's work inside a
  // waiting package, or the package itself. See ReviewCard in review.ts.
  | { type: "review"; cards: unknown[] }
  // A card's summary was written since the queue was last sent: ask again.
  | { type: "review_changed" }
  // The answer to a "report" request, sent only to the viewer that asked.
  | { type: "report"; kind: string; title: string; text: string }
  // Something to hear: a spoken sentence or the user's own sound, as raw
  // 16-bit little-endian samples in base64.
  | { type: "speech"; agent: string; event: string; text: string; rate: number; channels: number; audio: string }
  // The cache timer (cache.ts): how long ago this agent last replied, how long
  // its conversation is kept stored after a reply, and how large it is. A prompt
  // within keptMinutes of its last reply is cheap; one after it stores the whole
  // conversation again. idleSeconds is -1 for an agent that has not replied yet.
  | { type: "cache"; agent: string; idleSeconds: number; keptMinutes: number; context: number }
  // Rooms (rooms.ts; the recipe format is docs/rooms-plan.md section 1).
  // The library, and the draft being written, if there is one.
  | {
      type: "rooms";
      rooms: { id: string; name: string; description: string; source: "builtin" | "kept"; ok: boolean; problem: string; cost: number }[];
      draft: { id: "draft"; agent: string; revision: number; ok: boolean } | null;
    }
  // One room's recipe, normalised: every field present, numbers in range.
  | { type: "room"; id: string; revision: number; cost: number; warnings: string[]; recipe: Record<string, unknown> }
  // Why a room (usually the draft) cannot be shown. The room on show stays.
  | { type: "room_problem"; id: string; revision: number; errors: string[] }
  // What a headset found when it built a room, passed on to the other viewers.
  | { type: "room_status"; id: string; revision: number; ok: boolean; level: number; fps: number; worstMs: number; problem: string }
  // Sent only to viewers on this PC: a headset is waiting to be let in.
  | { type: "pair_request"; id: string; device: string; number: string; address: string }
  | { type: "pair_closed"; id: string };

// Viewer -> brain
export type ViewerMessage =
  | { type: "prompt"; agent: string; text: string }
  | { type: "approval"; agent: string; approvalId: string; optionId: string }
  | { type: "cancel"; agent: string }
  // A fresh start: the agent writes itself a handoff note, its conversation is
  // put away, and a new one starts from the note (fresh.ts). Saves tokens.
  // how: "ask" the agent for the note, or build it from the "record" of its terminal. Left
  // out, the brain asks only an agent that replied within the time its conversation is kept.
  | { type: "fresh_start"; agent: string; how?: "ask" | "record" }
  // own_copy: give the agent its own copy of the repository, on its own branch.
  // kind: which agent program; "claude" when left out.
  | { type: "add_agent"; name: string; cwd: string; own_copy?: boolean; role?: "lead"; kind?: AgentKind }
  | { type: "remove_agent"; agent: string }
  // Make this agent a lead, beside any others (again to end its team).
  | { type: "set_lead"; agent: string }
  // The user's answer to a package: approve merges it and runs its commands.
  // With approve false, "note" is passed to the lead as what to change.
  | { type: "package_answer"; id: string; approve: boolean; note?: string }
  // Ask for the review queue as it stands (answered with "review").
  | { type: "review" }
  // Stop and start the brain again. Agents keep their conversations.
  | { type: "restart_brain" }
  // "usage" is the tokens each agent has used (usage.ts).
  // Ask for a plain-text report: "board" (everyone), "changes" (one agent's folder),
  // "folders" (projects on the PC), "projects_folder" (where a new project would
  // go) or "away" (what changed in the last away_seconds).
  | { type: "report"; kind: string; agent?: string; away_seconds?: number }
  // Make a new, empty project in the projects folder.
  | { type: "new_project"; name: string }
  // Bring the guide back after it was removed.
  | { type: "guide" }
  | { type: "set_option"; agent: string; id: string; value: string }
  // Rooms, the user's own presses (roomstudio.ts). make_room starts the room
  // maker with these words, or gives them to the one already there. keep_room
  // copies the last good draft into the library under a name. discard_room
  // throws the room being made away. remove_room deletes a kept room.
  | { type: "make_room"; text: string }
  | { type: "keep_room"; name?: string; replace?: boolean }
  | { type: "discard_room" }
  | { type: "remove_room"; id: string }
  // Ask for one room's recipe; "draft" is the one being written.
  | { type: "get_room"; id: string }
  // Be sent every good revision of the draft (and its problems) until off or disconnected.
  | { type: "watch_room"; on: boolean }
  // A headset's report on a room it built. level: 0 the full room.
  | { type: "room_status"; id: string; revision: number; ok: boolean; level: number; fps: number; worstMs: number; problem: string }
  // A string value is for a setting in words.
  | { type: "set_setting"; key: string; value: number | string }
  | { type: "reset_settings" }
  // Accepted only from a viewer on this PC.
  | { type: "pair_answer"; id: string; allow: boolean };
