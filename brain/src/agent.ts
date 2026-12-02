import { spawn, type ChildProcess } from "node:child_process";
import { existsSync, statSync } from "node:fs";
import { resolve } from "node:path";
import { Readable, Writable } from "node:stream";
import {
  client,
  methods,
  ndJsonStream,
  PROTOCOL_VERSION,
  type ActiveSession,
  type ClientConnection,
  type RequestPermissionRequest,
  type RequestPermissionResponse,
  type SessionConfigOption,
  type SessionUpdate,
  type StopReason,
} from "@agentclientprotocol/sdk";
import type {
  AgentKind,
  AgentOption,
  AgentSnapshot,
  AgentState,
  Approval,
  BrainMessage,
  OutputEntry,
  OutputKind,
} from "./protocol.ts";
import { loadSession, saveSession } from "./sessions.ts";
import { allowedByRule } from "./rules.ts";
import { workspaceOf, type Workspace } from "./workspace.ts";
import { adapterCommand, isAgentKind, KIND_NAMES, looksSignedOut, MANUAL_MODE, RESUMES, SHOWN_OPTIONS, SIGN_IN, UNTRIED, USES_TIERS } from "./kinds.ts";

const MAX_ENTRIES = 500;
const MAX_INPUT_PREVIEW = 2000;

// How each agent program starts, the mode in which it asks before every change
// (Nthplace never lets an agent run in any other), and what else differs
// between programs, are in kinds.ts.

// Settings can hold "allow" rules that let matching actions run with no request
// at all. "Ask" rules outrank "allow" rules, so there is one for every tool that
// changes things or reaches the network.
const ALWAYS_ASK_TOOLS = ["Bash", "PowerShell", "Edit", "Write", "NotebookEdit", "WebFetch", "WebSearch"];

// An agent in Nthplace is a blank tool for working on code (the user's decision,
// 2026-11-30). It starts with none of the user's own Claude Code setup: no
// personal settings, no plugins or skills, no connectors (mail, documents,
// payments and so on, which an agent here has no business reaching), and only
// the tools below. The project's own CLAUDE.md files and settings still load.
//
// It also starts small. Measured with `node test/baseline.mjs`: a new
// conversation was about 21,000 tokens with everything the user has, and is
// about 9,000 like this. Every reply rereads that, and every fresh start
// stores it again.
//
// `--full-agents` on the brain's command line gives agents the user's whole
// setup back, as before.
const AGENT_TOOLS = ["Bash", "Read", "Edit", "Write", "Glob", "Grep", "TodoWrite", "WebFetch", "WebSearch"];

// A conversation is compacted by the agent program when it passes this many
// tokens (the user's choice: "150 is gold"). Left alone, a conversation on the
// newest models is not compacted until about 967,000, and every reply rereads
// all of it. This is the backstop; a fresh start (fresh.ts) is the better tool.
const COMPACT_ABOVE = 150_000;

// The session options a viewer may see and change are SHOWN_OPTIONS in
// kinds.ts, in the order they are put back after a restart (the model first:
// it decides which efforts exist). Anything not listed stays out of reach. In
// particular the agent's "mode" option must never be listed: it would let a
// viewer switch off always-ask.

function shownOptions(kind: AgentKind, list: SessionConfigOption[]): AgentOption[] {
  const shown: AgentOption[] = [];
  for (const id of SHOWN_OPTIONS[kind]) {
    const option = list.find((o) => o.id === id);
    if (!option || option.type !== "select") continue;
    const choices: AgentOption["choices"] = [];
    for (const entry of option.options) {
      for (const c of "options" in entry ? entry.options : [entry]) {
        choices.push({ value: c.value, name: c.name, description: c.description ?? "" });
      }
    }
    const current = choices.find((c) => c.value === option.currentValue);
    // For "default" the agent names a model in the description, but that was
    // seen to be wrong (it said Opus while the session ran Fable), so the label
    // does not repeat it.
    const label = option.currentValue === "default" ? "Account default" : (current?.name ?? option.currentValue);
    shown.push({ id: option.id, name: option.name, value: option.currentValue, label, choices });
  }
  return shown;
}

function sessionMeta(kind: AgentKind): Record<string, unknown> {
  switch (kind) {
    // Gemini CLI starts with the user's own setup; its mode is kept at "default".
    case "gemini":
      return {};
    // Nothing for Kiro, on purpose: its `_meta.kiro.policyPreset` would let
    // actions run unasked. Never send one.
    case "kiro":
      return {};
    case "claude":
      if (Agent.fullSetup) {
        // The user's whole setup (CLAUDE.md, plugins, skills, MCP servers), with the ask
        // rules laid over it. Known gap: MCP tools the user has allowed still run unasked.
        return { claudeCode: { options: { extraArgs: { settings: JSON.stringify({ permissions: { ask: ALWAYS_ASK_TOOLS }, autoCompactWindow: COMPACT_ABOVE }) } } } };
      }
      return {
        claudeCode: {
          options: {
            // The project's settings and CLAUDE.md files, not the user's own.
            settingSources: ["project", "local"],
            // No MCP servers but the ones the brain passes (none).
            strictMcpConfig: true,
            skills: [],
            tools: AGENT_TOOLS,
            settings: {
              permissions: { ask: ALWAYS_ASK_TOOLS },
              disableClaudeAiConnectors: true,
              autoCompactWindow: COMPACT_ABOVE,
            },
          },
        },
      };
  }
}

function errText(e: unknown): string {
  if (e instanceof Error) return e.message;
  return typeof e === "string" ? e : JSON.stringify(e);
}

function preview(input: unknown): string | null {
  if (input === undefined || input === null) return null;
  const text = typeof input === "string" ? input : JSON.stringify(input, null, 2);
  return text.length > MAX_INPUT_PREVIEW ? text.slice(0, MAX_INPUT_PREVIEW) + "\n…" : text;
}

// `options` holds what the user chose for this agent before (model, effort...).
export type AgentSpec = { name: string; kind: AgentKind; cwd: string; options?: Record<string, string> };

// Checks a requested agent and returns its spec, or throws with a message fit
// to show the user. Used for the command line and for agents added later.
export function checkAgentSpec(name: string, folder: string, taken: Iterable<string>, kind: AgentKind = "claude"): AgentSpec {
  if (!/^[A-Za-z0-9_-]{1,32}$/.test(name)) throw new Error(`agent name "${name}" must be 1-32 letters, digits, - or _`);
  for (const other of taken) if (other === name) throw new Error(`there is already an agent named "${name}"`);
  if (!isAgentKind(kind)) throw new Error(`unknown agent program "${kind}"`);
  if (UNTRIED.has(kind) && !Agent.tryNewKinds) {
    throw new Error(`${KIND_NAMES[kind]} agents are not switched on yet: they have not passed Nthplace's safety check. Start the brain with --try-agents to use them anyway.`);
  }
  const cwd = resolve(folder);
  if (!existsSync(cwd) || !statSync(cwd).isDirectory()) throw new Error(`folder not found: ${cwd}`);
  return { name, kind, cwd };
}

export class Agent {
  readonly name: string;
  readonly kind: AgentKind;
  readonly cwd: string;
  // Its own copy of a repository, if it has one.
  readonly workspace: Workspace | null;
  // How many requests the rules have allowed for this agent since it started.
  allowedByRule = 0;
  // Off when the brain is started with --ask-everything.
  static rulesEnabled = true;
  // True when the brain was started with --full-agents: agents get the user's whole Claude Code setup.
  static fullSetup = false;
  // True when the brain was started with --try-agents: programs in UNTRIED (kinds.ts) may start.
  static tryNewKinds = false;
  // For an agent that only talks (the guide): every request to use a tool is
  // refused at once, so it never sits waiting on the user. Refusing is always safe.
  refuseTools = false;
  // How many requests a lead has allowed for this agent since it started.
  allowedByLead = 0;
  // Tier 2: set by the team code. Returns null when the user must decide.
  static askLead: ((agent: Agent, title: string, toolKind: string | null, rawInput: unknown) => Promise<{ verdict: "allow" | "deny" | "user"; reason?: string; by?: string }> | null) | null = null;

  get state(): AgentState {
    return this.#state;
  }

  #state: AgentState = "working";
  #detail: string | null = "starting";
  #approvals: Approval[] = [];
  #output: OutputEntry[] = [];
  #options: AgentOption[] = [];
  // What the user chose, by option id. Saved, and put back when the agent starts.
  #chosen: Record<string, string>;

  #emit: (msg: BrainMessage) => void;
  #child: ChildProcess | null = null;
  #conn: ClientConnection | null = null;
  #session: ActiveSession | null = null;
  #alive = false;
  #stopping = false;
  #lastStderr = "";

  #pending = new Map<string, (r: RequestPermissionResponse) => void>();
  #nextApprovalId = 1;
  #nextEntryId = 1;
  // The text entry currently being streamed into, if any.
  #open: { id: number; kind: OutputKind } | null = null;
  #toolEntries = new Map<string, number>();
  // The session to pick up again after a restart, if one was saved.
  #resumeId: string | null = null;
  // Set while a fresh start is under way: the line its terminal shows for it.
  #freshNote: string | null = null;
  #saveTimer: NodeJS.Timeout | undefined;

  constructor(spec: AgentSpec, emit: (msg: BrainMessage) => void) {
    this.name = spec.name;
    this.kind = spec.kind;
    this.cwd = spec.cwd;
    this.workspace = workspaceOf(spec.cwd);
    this.#chosen = { ...spec.options };
    this.#emit = emit;
    // Bring back what this agent's terminal showed before the brain restarted.
    const saved = loadSession(this.name);
    if (saved) {
      this.#output = saved.output.slice(-MAX_ENTRIES);
      this.#nextEntryId = saved.nextEntryId;
      // Whatever was running then is not running now.
      for (const entry of this.#output) {
        if (entry.kind === "tool" && (entry.status === "pending" || entry.status === "in_progress")) entry.status = "failed";
      }
      // A session belongs to its folder, and only some programs can pick one up (kinds.ts).
      if (saved.sessionId && saved.cwd === this.cwd && RESUMES[this.kind]) this.#resumeId = saved.sessionId;
    }
  }

  get chosenOptions(): Record<string, string> {
    return this.#chosen;
  }

  // The id of its conversation, which the agent program keeps on disk. Undefined
  // until it has started one.
  get sessionId(): string | undefined {
    return this.#session?.sessionId ?? this.#resumeId ?? undefined;
  }

  snapshot(): AgentSnapshot {
    return {
      name: this.name,
      kind: this.kind,
      cwd: this.cwd,
      state: this.#state,
      detail: this.#detail,
      approvals: this.#approvals,
      output: this.#output,
      options: this.#options,
      ...(this.workspace ? { home: this.workspace.home, branch: this.workspace.branch } : {}),
    };
  }

  async start(): Promise<void> {
    try {
      const { command, args } = adapterCommand(this.kind);
      const child = spawn(command, args, { cwd: this.cwd, stdio: ["pipe", "pipe", "pipe"] });
      this.#child = child;
      child.on("error", (e) => this.#fail(`could not start agent: ${e.message}`));
      child.on("exit", (code, signal) => {
        // A program that was ended on purpose, or replaced by a fresh start, is not a failure.
        if (this.#stopping || this.#child !== child) return;
        const tail = this.#lastStderr ? `: ${this.#lastStderr}` : "";
        this.#fail(`agent process exited (${signal ?? code})${tail}`);
      });
      child.stderr!.setEncoding("utf8");
      child.stderr!.on("data", (chunk: string) => {
        const lines = chunk.split(/\r?\n/).filter((l) => l.trim());
        if (lines.length) this.#lastStderr = lines[lines.length - 1]!.slice(0, 300);
        for (const line of lines) console.error(`[${this.name}] ${line}`);
      });

      const stream = ndJsonStream(
        Writable.toWeb(child.stdin!) as WritableStream<Uint8Array>,
        Readable.toWeb(child.stdout!) as ReadableStream<Uint8Array>,
      );
      // We advertise no fs or terminal capabilities, so the only request the
      // agent can send us is a permission request. It always goes to the UI.
      const app = client({ name: "nthplace-brain" }).onRequest(
        methods.client.session.requestPermission,
        (ctx) => this.#onPermission(ctx.params, ctx.signal),
      );
      const conn = app.connect(stream);
      this.#conn = conn;

      await conn.agent.request(methods.agent.initialize, {
        protocolVersion: PROTOCOL_VERSION,
        clientCapabilities: {},
        clientInfo: { name: "nthplace-brain", version: "0.0.0" },
      });
      const request = { cwd: this.cwd, mcpServers: [], _meta: sessionMeta(this.kind) };
      let note: string | null = null;
      let resumed = false;
      if (this.#resumeId) {
        const sessionId = this.#resumeId;
        try {
          const response = await conn.agent.request(methods.agent.session.resume, { ...request, sessionId });
          // The SDK only builds its session helper for new sessions in public;
          // this is the same call it makes itself after "session/new".
          this.#session = (conn.agent as unknown as { attachSession(r: object): ActiveSession }).attachSession({
            ...response,
            sessionId,
          });
          resumed = true;
          note = "Nthplace restarted. This agent remembers the conversation above.";
        } catch (e) {
          note = `Nthplace restarted, and the earlier conversation could not be picked up (${errText(e)}). This is a new conversation: the agent does not remember the above.`;
        }
      } else if (this.#freshNote) {
        note = this.#freshNote;
      } else if (this.#output.length) {
        note = "Nthplace restarted. This is a new conversation: the agent does not remember the above.";
      }
      this.#session ??= await conn.agent.buildSession(request).start();
      this.#resumeId = this.#session.sessionId;
      // The Claude adapter starts in "auto" mode (it decides approvals itself)
      // unless told otherwise. Refuse to run unless the agent is asking us.
      // A program with no such mode (Kiro) asks because no auto-allow preset
      // was sent (kinds.ts).
      const modes = this.#session.modes;
      const manual = MANUAL_MODE[this.kind];
      if (manual !== null) {
        if (!modes?.availableModes.some((m) => m.id === manual)) {
          throw new Error(`agent does not offer the "${manual}" (always ask) mode`);
        }
        // A picked-up session is always told again, whatever it reports.
        if (resumed || modes.currentModeId !== manual) await this.#setManualMode();
      }
      if (note) this.#addEntry("system", { text: note });
      this.#save();
      // This SDK version keeps the session's options in a private field.
      const initial = (this.#session as unknown as { sessionResponse?: { configOptions?: SessionConfigOption[] | null } })
        .sessionResponse?.configOptions;
      this.#applyOptions(initial ?? []);
      // Read the agent's updates from here on, in order. Started any later, an
      // update left over from the mode change would overwrite restored options.
      void this.#readLoop(this.#session);
      await this.#restoreOptions();
      this.#alive = true;
      this.#setState("idle");
    } catch (e) {
      const why = errText(e);
      this.#fail(`could not start agent: ${why}${looksSignedOut(why) ? ` ${KIND_NAMES[this.kind]} needs signing in on this PC. ${SIGN_IN[this.kind]}` : ""}`);
    }
  }

  stop(): void {
    this.#stopping = true;
    this.#alive = false;
    this.#save();
    this.#child?.kill();
  }

  // A fresh start: ends this agent's conversation and begins a new one in the
  // same folder, with the same model and other choices. Its terminal keeps what
  // it showed, with `note` under it; the agent itself no longer remembers any of
  // it. Its files are untouched. Each reply rereads the whole conversation, so
  // this is what stops a long one costing more with every step (fresh.ts).
  async fresh(note: string): Promise<void> {
    if (this.#state === "working" || this.#state === "needs_approval") throw new Error(`${this.name} is busy`);
    if (this.#freshNote) throw new Error(`${this.name} is already starting again`);
    this.#freshNote = note;
    this.#alive = false;
    this.#cancelAllApprovals();
    const old = this.#child;
    this.#child = null;
    this.#conn = null;
    this.#session = null;
    this.#resumeId = null;
    this.#open = null;
    old?.kill();
    try {
      await this.start();
    } finally {
      this.#freshNote = null;
    }
    if (!this.#alive) throw new Error(this.#detail ?? "the new conversation did not start");
  }

  // Writes down the session id and the terminal's contents, so the agent can
  // carry on after the brain restarts.
  #save(): void {
    clearTimeout(this.#saveTimer);
    this.#saveTimer = undefined;
    if (!this.#resumeId) return;
    saveSession(this.name, {
      sessionId: this.#resumeId,
      cwd: this.cwd,
      nextEntryId: this.#nextEntryId,
      output: this.#output,
    });
  }

  // Output streams in many small pieces, so the file is written once it settles.
  #saveSoon(): void {
    if (this.#saveTimer || this.#stopping) return;
    this.#saveTimer = setTimeout(() => this.#save(), 1000);
    this.#saveTimer.unref();
  }

  // A line from the brain itself in this agent's terminal. The agent does not read it.
  note(text: string): void {
    this.#addEntry("system", { text });
  }

  prompt(text: string): void {
    if (!this.#alive || !this.#session) throw new Error(`${this.name} is not running`);
    if (this.#state === "working" || this.#state === "needs_approval") {
      throw new Error(`${this.name} is busy`);
    }
    this.#open = null;
    this.#addEntry("user", { text });
    this.#setState("working");
    // A normal finish arrives through the read loop as a "stop" message, in
    // order with the output. Only failures are handled here.
    this.#session.prompt(text).catch((e) => {
      if (!this.#alive) return;
      this.#addEntry("system", { text: `Prompt failed: ${errText(e)}` });
      this.#cancelAllApprovals();
      this.#setState("error", errText(e));
    });
  }

  resolveApproval(approvalId: string, optionId: string): void {
    const approval = this.#approvals.find((a) => a.id === approvalId);
    if (!approval) throw new Error(`no pending approval ${approvalId} on ${this.name}`);
    const option = approval.options.find((o) => o.optionId === optionId);
    if (!option) throw new Error(`approval ${approvalId} has no option ${optionId}`);
    this.#addEntry("system", { text: `You chose "${option.name}" for: ${approval.title}` });
    this.#settle(approvalId, { outcome: { outcome: "selected", optionId } });
  }

  // Changes one of the agent's options (model, effort, fast mode).
  async setOption(id: string, value: string): Promise<void> {
    if (!this.#alive || !this.#session) throw new Error(`${this.name} is not running`);
    if (this.#state === "working" || this.#state === "needs_approval") {
      throw new Error(`${this.name} is busy; change this when its turn is over`);
    }
    const option = this.#options.find((o) => o.id === id);
    if (!option) throw new Error(`${this.name} has no option named ${id}`);
    if (!option.choices.some((c) => c.value === value)) throw new Error(`${option.name} cannot be set to ${value}`);
    if (option.value !== value) await this.#sendOption(id, value);
    this.#chosen[id] = value;
    const now = this.#options.find((o) => o.id === id);
    this.#open = null;
    this.#addEntry("system", { text: `${option.name} is now ${now?.label ?? value}.` });
  }

  cancel(): void {
    if (!this.#alive || !this.#session || !this.#conn) return;
    if (this.#state !== "working" && this.#state !== "needs_approval") return;
    // ACP: pending permission requests must be answered "cancelled" on cancel.
    this.#cancelAllApprovals();
    void this.#conn.agent
      .notify(methods.agent.session.cancel, { sessionId: this.#session.sessionId })
      .catch(() => {});
  }

  // --- internals ---

  async #setManualMode(): Promise<void> {
    const modeId = MANUAL_MODE[this.kind];
    if (modeId === null) return;
    await this.#conn!.agent.request(methods.agent.session.setMode, {
      sessionId: this.#session!.sessionId,
      modeId,
    });
  }

  async #sendOption(id: string, value: string): Promise<void> {
    const response = await this.#conn!.agent.request(methods.agent.session.setConfigOption, {
      sessionId: this.#session!.sessionId,
      configId: id,
      value,
    });
    this.#applyOptions(response.configOptions);
  }

  // Puts back what the user chose last time. A choice that no longer exists
  // (a retired model, say) is skipped and the agent keeps its default.
  async #restoreOptions(): Promise<void> {
    for (const id of SHOWN_OPTIONS[this.kind]) {
      const value = this.#chosen[id];
      const option = this.#options.find((o) => o.id === id);
      if (value === undefined || !option || option.value === value) continue;
      try {
        if (!option.choices.some((c) => c.value === value)) throw new Error("it is no longer offered");
        await this.#sendOption(id, value);
      } catch (e) {
        this.#addEntry("system", { text: `Could not set ${option.name} back to ${value}: ${errText(e)}` });
      }
    }
  }

  #applyOptions(list: SessionConfigOption[]): void {
    const next = shownOptions(this.kind, list);
    if (JSON.stringify(next) === JSON.stringify(this.#options)) return;
    this.#options = next;
    this.#emit({ type: "options", agent: this.name, options: next });
  }

  #setState(state: AgentState, detail: string | null = null): void {
    this.#state = state;
    this.#detail = detail;
    this.#emit({
      type: "state",
      agent: this.name,
      state,
      detail,
      approvals: this.#approvals,
      ts: Date.now(),
    });
  }

  #fail(detail: string): void {
    if (this.#state === "error" && !this.#alive) return;
    this.#alive = false;
    this.#cancelAllApprovals();
    this.#setState("error", detail);
  }

  #onPermission(
    params: RequestPermissionRequest,
    signal: AbortSignal,
  ): Promise<RequestPermissionResponse> {
    if (this.refuseTools) {
      const reject = params.options.find((o) => o.kind === "reject_once");
      if (reject) {
        this.#addEntry("system", { text: `Not allowed for this agent: ${params.toolCall.title ?? "request"}` });
        return Promise.resolve({ outcome: { outcome: "selected", optionId: reject.optionId } });
      }
    }
    // Tier 1: an agent in its own copy of the repository may change files in
    // that copy and run a few read-only commands with nobody asked. Everything
    // else still goes to the user. See rules.ts for exactly what is allowed.
    // Tiers 1 and 2 read the request's input in Claude Code's shape, so other
    // programs' requests all go to the user (kinds.ts).
    if (!USES_TIERS[this.kind]) return this.#askUser(params, signal);
    if (this.workspace && Agent.rulesEnabled) {
      const reason = allowedByRule(this.workspace.folder, params.toolCall.kind ?? null, params.toolCall.rawInput);
      const allow = reason ? params.options.find((o) => o.kind === "allow_once") : undefined;
      if (reason && allow) {
        this.allowedByRule++;
        this.#addEntry("system", { text: `Allowed by rule (${reason}): ${params.toolCall.title ?? "request"}` });
        return Promise.resolve({ outcome: { outcome: "selected", optionId: allow.optionId } });
      }
    }
    // Tier 2: a worker's request that stays inside its own copy may be decided
    // by its lead. Anything else, or a lead that passes, goes to the user.
    if (Agent.rulesEnabled && Agent.askLead) {
      const title = params.toolCall.title ?? "request";
      const waiting = Agent.askLead(this, title, params.toolCall.kind ?? null, params.toolCall.rawInput);
      if (waiting) {
        this.#setState("working", "the request is being checked");
        return waiting.then((answer) => {
          const pick = (kind: string) => params.options.find((o) => o.kind === kind);
          const allow = pick("allow_once");
          const reject = pick("reject_once");
          if (answer.verdict === "allow" && allow) {
            this.allowedByLead++;
            this.#addEntry("system", { text: `Allowed by the ${answer.by ?? "lead"}: ${title}` });
            this.#setState("working");
            return { outcome: { outcome: "selected", optionId: allow.optionId } } as RequestPermissionResponse;
          }
          if (answer.verdict === "deny" && reject) {
            this.#addEntry("system", { text: `Refused by the ${answer.by ?? "lead"}: ${title}${answer.reason ? ` (${answer.reason})` : ""}` });
            this.#setState("working");
            return { outcome: { outcome: "selected", optionId: reject.optionId } } as RequestPermissionResponse;
          }
          return this.#askUser(params, signal);
        });
      }
    }
    return this.#askUser(params, signal);
  }

  // Tier 3, and everything from an agent that is not a worker: the user decides.
  #askUser(params: RequestPermissionRequest, signal: AbortSignal): Promise<RequestPermissionResponse> {
    const id = `a${this.#nextApprovalId++}`;
    const approval: Approval = {
      id,
      toolCallId: params.toolCall.toolCallId,
      title: params.toolCall.title ?? "Permission requested",
      toolKind: params.toolCall.kind ?? null,
      input: preview(params.toolCall.rawInput),
      // "Allow always" would let later requests skip the UI, so it is never offered.
      options: params.options
        .filter((o) => o.kind !== "allow_always")
        .map((o) => ({ optionId: o.optionId, name: o.name, kind: o.kind })),
    };
    return new Promise((resolve) => {
      this.#pending.set(id, resolve);
      this.#approvals = [...this.#approvals, approval];
      // If the agent withdraws the request, drop it from the UI.
      signal.addEventListener(
        "abort",
        () => this.#settle(id, { outcome: { outcome: "cancelled" } }),
        { once: true },
      );
      this.#setState("needs_approval");
    });
  }

  #settle(id: string, response: RequestPermissionResponse): void {
    const resolve = this.#pending.get(id);
    if (!resolve) return;
    this.#pending.delete(id);
    this.#approvals = this.#approvals.filter((a) => a.id !== id);
    resolve(response);
    this.#setState(this.#approvals.length ? "needs_approval" : "working");
  }

  #cancelAllApprovals(): void {
    for (const resolve of this.#pending.values()) resolve({ outcome: { outcome: "cancelled" } });
    this.#pending.clear();
    this.#approvals = [];
  }

  async #readLoop(session: ActiveSession): Promise<void> {
    for (;;) {
      let msg;
      try {
        msg = await session.nextUpdate();
      } catch (e) {
        if (!this.#stopping && this.#session === session) this.#fail(`lost connection to agent: ${errText(e)}`);
        return;
      }
      if (msg.kind === "stop") this.#onStop(msg.stopReason);
      else this.#onUpdate(msg.update);
    }
  }

  #onStop(reason: StopReason): void {
    this.#open = null;
    this.#cancelAllApprovals();
    if (reason === "end_turn") this.#setState("done");
    else if (reason === "cancelled") this.#setState("idle", "cancelled");
    else this.#setState("error", `stopped: ${reason}`);
  }

  #onUpdate(update: SessionUpdate): void {
    switch (update.sessionUpdate) {
      case "agent_message_chunk":
        if (update.content.type === "text") this.#appendText("agent", update.content.text);
        break;
      case "agent_thought_chunk":
        if (update.content.type === "text") this.#appendText("thought", update.content.text);
        break;
      case "tool_call": {
        this.#open = null;
        const id = this.#addEntry("tool", {
          title: update.title ?? "tool",
          status: update.status ?? "pending",
        });
        this.#toolEntries.set(update.toolCallId, id);
        break;
      }
      case "tool_call_update": {
        const id = this.#toolEntries.get(update.toolCallId);
        if (id === undefined) break;
        const entry = this.#output.find((e) => e.id === id);
        if (!entry) break;
        const change: { title?: string; status?: string } = {};
        if (update.title) change.title = entry.title = update.title;
        if (update.status) change.status = entry.status = update.status;
        if (change.title || change.status) {
          this.#saveSoon();
          this.#emit({ type: "output", agent: this.name, entryId: id, kind: "tool", ...change });
        }
        break;
      }
      case "current_mode_update": {
        // If anything moves the agent out of always-ask mode, put it back. If
        // that fails, stop the agent rather than let it approve its own work.
        const manual = MANUAL_MODE[this.kind];
        if (manual === null || update.currentModeId === manual) break;
        this.#addEntry("system", {
          text: `Agent switched to "${update.currentModeId}" mode. Nthplace switched it back to always-ask.`,
        });
        this.#setManualMode().catch((e) => {
          this.#child?.kill();
          this.#fail(`could not return agent to always-ask mode: ${errText(e)}`);
        });
        break;
      }
      case "config_option_update":
        this.#applyOptions(update.configOptions);
        break;
      default:
        // Plans, usage and the rest are not shown yet.
        break;
    }
  }

  #appendText(kind: OutputKind, text: string): void {
    if (!text) return;
    if (this.#open && this.#open.kind === kind) {
      const entry = this.#output.find((e) => e.id === this.#open!.id);
      if (entry) {
        entry.text += text;
        this.#saveSoon();
        this.#emit({ type: "output", agent: this.name, entryId: entry.id, kind, text });
        return;
      }
    }
    const id = this.#addEntry(kind, { text });
    this.#open = { id, kind };
  }

  #addEntry(kind: OutputKind, fields: { text?: string; title?: string; status?: string }): number {
    const id = this.#nextEntryId++;
    const entry: OutputEntry = { id, kind, text: fields.text ?? "" };
    if (fields.title !== undefined) entry.title = fields.title;
    if (fields.status !== undefined) entry.status = fields.status;
    this.#output.push(entry);
    if (this.#output.length > MAX_ENTRIES) this.#output.shift();
    this.#saveSoon();
    this.#emit({ type: "output", agent: this.name, entryId: id, kind, ...fields });
    return id;
  }
}
