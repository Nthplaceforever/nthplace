// A stand-in brain with scripted agents, for trying the headset interface
// without real agents (no tokens, nothing touched). It speaks just enough of
// docs/protocol.md for the headset to draw every state.
//
//   node test/fakebrain.mjs [--port 4486] [--agents 3]
//
// Point the headset at it:  adb reverse tcp:4477 tcp:4486   (undo: adb reverse --remove tcp:4477)
// Drive it from the PC:     curl "http://127.0.0.1:4486/do?cmd=approval&agent=api"
//   cmd = approval | done | working | error | say (&text=) | package | team | add (&name=&cwd=) | remove | reset
//         away (a scripted absence: one agent finishes, one asks, one fails, one keeps working)
//
// Rooms are the real thing (src/rooms.ts), in a folder of their own so the
// user's are never touched: --home <folder> (default: a new temporary folder,
// printed at the start). Kept rooms go in <home>/rooms, the draft is
// <home>/rooms-studio/room.json.
import { createServer } from "node:http";
import { WebSocketServer } from "ws";
import { mkdtempSync, readFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { Journal, awayText } from "../src/away.ts";

const arg = (name, fallback) => { const i = process.argv.indexOf(name); return i > 0 ? process.argv[i + 1] : fallback; };
const port = Number(arg("--port", 4486));
// Must be set before rooms.ts (and store.ts behind it) is loaded.
process.env.NTHPLACE_HOME = arg("--home", null) ?? mkdtempSync(join(tmpdir(), "nebula-fake-"));
// review.ts loads store.ts too, so it is loaded here, after the folder is set, never at the top:
// loaded first it fixed the folder to the user's real one, and the stand-in read and watched that.
const { buildCards } = await import("../src/review.ts");
const { startRooms, handleRoomMessage, roomsHello, forgetRoomViewer, setDraft, tellRooms, keepDraft, resetDraft, STUDIO_DIR } = await import("../src/rooms.ts");
// Making a room, without a model: make_room only marks the draft as the room
// maker's. Whoever runs the check plays the agent by saving rooms-studio/room.json.
function studio(m) {
  if (m.type === "make_room") { setDraft(STUDIO_DIR + "/room.json", "room-maker"); tellRooms(); return true; }
  if (m.type === "keep_room") { console.log("   kept:", JSON.stringify(keepDraft(m.name, m.replace === true))); return true; }
  if (m.type === "discard_room") { resetDraft(); return true; }
  return false;
}
const sockets = new Set();
const agents = new Map();
let lead = "";
let workers = [];
let pack = null;
let entry = 1;

const options = (model = "Sonnet 5.5") => [
  { id: "model", name: "Model", value: "sonnet", label: model, choices: [{ value: "sonnet", name: "Sonnet 5.5" }, { value: "opus", name: "Opus 5.5" }] },
  { id: "effort", name: "Effort", value: "medium", label: "Medium", choices: [{ value: "medium", name: "Medium" }, { value: "high", name: "High" }] },
];
// The same list the real brain keeps for "while you were out". Its clock can be
// moved, so a scripted absence looks like minutes passed.
let shift = 0;
const clock = () => Date.now() + shift;
const journal = new Journal((name) => agents.get(name), clock);
const send = (m) => { journal.note(m); const text = JSON.stringify(m); for (const s of sockets) if (s.readyState === 1) s.send(text); };
const snapshot = () => ({ type: "snapshot", protocol: 1, agents: [...agents.values()] });
const add = (name, cwd, lines = []) => {
  agents.set(name, { name, kind: "claude", cwd, state: "idle", detail: "", approvals: [], output: lines.map((l) => ({ id: entry++, kind: l[0], text: l[1], title: l[2] ?? "", status: l[3] ?? "" })), options: options() });
  send(snapshot());
};
const state = (name, s, detail = "") => { const a = agents.get(name); if (!a) return; a.state = s; a.detail = detail; send({ type: "state", agent: name, state: s, detail, approvals: a.approvals, ts: Date.now() }); };
const say = (name, kind, text, title = "", status = "") => { const a = agents.get(name); if (!a) return; const e = { id: entry++, kind, text, title, status }; a.output.push(e); send({ type: "output", agent: name, entryId: e.id, kind, text, title, status, ts: Date.now() }); };
const team = (extra = {}) => send({ type: "team", lead, workers, ...extra });
const approval = (name) => {
  const a = agents.get(name); if (!a) return;
  a.approvals = [{ id: "a" + entry++, toolCallId: "t" + entry, title: "Write src/server/routes/login.ts", toolKind: "edit", input: JSON.stringify({ file_path: a.cwd + "\\src\\server\\routes\\login.ts", content: "export function login(req, res) {\n  // check the password\n}\n" }), options: [{ optionId: "allow", name: "Allow", kind: "allow_once" }, { optionId: "reject", name: "Reject", kind: "reject_once" }] }];
  state(name, "needs_approval", "Write login.ts");
};
const makePackage = () => {
  // What the review queue reads a test result from: one worker's tests ran, the other's failed.
  workers.forEach((w, i) => say(w, "tool", "", "npm test", i === 0 ? "completed" : "failed"));
  pack = { id: "p" + entry++, lead, notes: "Added a login route and a test for it.\nChecked: the test passes in the worker's copy.\nNothing I am unsure about.", merges: workers.map((w) => ({ worker: w, branch: "agent/" + w, commits: ["0f4d4a0 " + w + ": add login"], files: ["src/server/routes/login.ts", "test/login.test.ts"], diff: "diff --git a/src/server/routes/login.ts b/src/server/routes/login.ts\n--- a/src/server/routes/login.ts\n+++ b/src/server/routes/login.ts\n@@ -1,2 +1,6 @@\n export function routes(app) {\n+  app.post('/login', login);\n }\n+export function login(req, res) {\n+  res.json({ ok: true });\n+}" })), commands: ["npm test"], state: "waiting", result: "" };
  send({ type: "package", package: pack });
};

function reset() {
  agents.clear(); lead = ""; workers = []; pack = null;
  add("guide", "C:\\Users\\you\\.nthplace\\guide", [["agent", "Welcome to Nthplace! What would you like to make or work on today?"]]);
  const n = Number(arg("--agents", 0));
  const demo = [
    ["api", "C:\\code\\shop-api", [["user", "add a login route"], ["agent", "I'll add a POST /login route and a test.\nFirst I'm reading the existing routes."], ["tool", "", "Read src/server/routes/index.ts", "completed"], ["agent", "The routes are registered in one place. Adding login there."]]],
    ["web", "C:\\code\\shop-web", [["user", "make the header sticky"], ["agent", "Done. The header now stays at the top while scrolling.\nI changed one CSS rule in header.css."]]],
    ["docs", "C:\\code\\shop-docs", [["agent", "Ready."]]],
  ];
  for (let i = 0; i < n && i < demo.length; i++) add(...demo[i]);
}
reset();

// The review queue, built by the real code from made-up counts and summaries.
function review(ws) {
  const cards = buildCards({
    agents: [...agents.values()],
    packages: pack && pack.state === "waiting" ? [pack] : [],
    changes: (worker) => ({ commit: "0f4d4a0", files: worker === workers[0]
      ? [{ path: "src/server/routes/login.ts", added: 42, removed: 3, note: "new" }, { path: "src/server/routes/index.ts", added: 2, removed: 0, note: "" }, { path: "package.json", added: 1, removed: 0, note: "" }]
      : [{ path: "test/login.test.ts", added: 58, removed: 0, note: "new" }, { path: "test/old-auth.test.ts", added: 0, removed: 31, note: "deleted" }] }),
    summary: (key) => (key.startsWith("agent/" + workers[0]) ? ["Added a POST /login route that checks a password and returns a session.", "Adds one package to package.json; passwords are compared in plain text."] : null),
  });
  ws.send(JSON.stringify({ type: "review", cards }));
}

function handle(m) {
  const a = typeof m.agent === "string" ? agents.get(m.agent) : null;
  if (m.type === "prompt" && a) {
    say(a.name, "user", m.text);
    state(a.name, "working", "thinking");
    setTimeout(() => {
      if (a.name === lead) {
        workers = ["builder-1", "builder-2"];
        for (const w of workers) if (!agents.has(w)) add(w, "C:\\Users\\you\\.nthplace\\work\\" + w, [["system", "Task from " + lead]]);
        say(a.name, "agent", "I'll split this in two.\n@task builder-1: add the login route\n@task builder-2: add a test for it");
        team({ event: "task", from: lead, to: "builder-1", text: "add the login route" });
        setTimeout(() => team({ event: "task", from: lead, to: "builder-2", text: "add a test" }), 600);
        for (const w of workers) state(w, "working", "editing");
        state(a.name, "done");
        setTimeout(() => { for (const w of workers) state(w, "done"); makePackage(); }, 6000);
      } else {
        say(a.name, "agent", "Here is what I would do for: " + m.text + "\n1. Read the code around it.\n2. Make the change.\n3. Run the tests.");
        state(a.name, "done");
      }
    }, 1500);
  } else if (m.type === "approval" && a) {
    a.approvals = [];
    say(a.name, "system", m.optionId === "allow" ? "Allowed." : "Refused.");
    state(a.name, "working");
    setTimeout(() => state(a.name, "done"), 1200);
  } else if (m.type === "cancel" && a) state(a.name, "idle", "stopped");
  else if (m.type === "remove_agent" && a) { agents.delete(a.name); workers = workers.filter((w) => w !== a.name); if (lead === a.name) lead = ""; send(snapshot()); team(); }
  else if (m.type === "add_agent") {
    // Like the real brain: busy while it starts, then idle; a lead then reads its brief.
    add(m.name, m.cwd, [["system", "Started in " + m.cwd]]);
    state(m.name, "working", "starting");
    setTimeout(() => {
      state(m.name, "idle");
      if (m.role !== "lead") return;
      lead = m.name; team();
      setTimeout(() => { state(m.name, "working", "reading its brief"); setTimeout(() => { say(m.name, "agent", "Understood. Give me a goal."); state(m.name, "done"); }, 2500); }, 800);
    }, 1500);
  }
  else if (m.type === "set_lead" && a) { lead = lead === a.name ? "" : a.name; team(); }
  else if (m.type === "package_answer" && pack) { if (m.note) console.log("   sent back with:", m.note); pack.state = m.approve ? "done" : "rejected"; pack.result = m.approve ? "Merged 2 branches. npm test: passed." : "Rejected."; send({ type: "package", package: pack }); }
  else if (m.type === "guide") { if (!agents.has("guide")) add("guide", "C:\\Users\\you\\.nthplace\\guide", [["agent", "Hello again."]]); }
}

function report(ws, m) {
  let text = "";
  if (m.kind === "folders") text = ["shop-api\tC:\\code\\shop-api\tin use", "shop-web\tC:\\code\\shop-web\t", "shop-docs\tC:\\code\\shop-docs\t", "nthplace\tC:\\Users\\you\\nthplace\t", "podcast-site\tC:\\Users\\you\\podcast-site\t", "data-notebook\tC:\\Users\\you\\data-notebook\t", "team-wiki\tC:\\Users\\you\\team-wiki\t", "todo-app\tC:\\Users\\you\\todo-app\t", "recipes\tC:\\Users\\you\\Documents\\recipes\t", "newsletter\tC:\\Users\\you\\newsletter\t", "portfolio\tC:\\Users\\you\\portfolio\t", "budget-tool\tC:\\Users\\you\\budget-tool\t"].join("\n");
  else if (m.kind === "away") {
    const seconds = typeof m.away_seconds === "number" && m.away_seconds > 0 ? m.away_seconds : 1800;
    text = awayText(journal.rows([...agents.values()], pack, seconds), seconds, clock());
  }
  else if (m.kind === "board") text = [...agents.values()].map((a) => a.name.padEnd(12) + a.state.padEnd(16) + a.cwd).join("\n");
  else text = "src/server/routes/login.ts   +12 -0\ntest/login.test.ts           +20 -0";
  ws.send(JSON.stringify({ type: "report", kind: m.kind, title: m.kind === "away" ? "While you were out" : m.kind === "board" ? "Work board" : m.kind === "folders" ? "Projects" : "Changes", text }));
}

const server = createServer((req, res) => {
  const url = new URL(req.url, "http://x");
  if (url.pathname === "/do") {
    const q = Object.fromEntries(url.searchParams);
    if (q.cmd === "approval") approval(q.agent);
    else if (q.cmd === "say") say(q.agent, q.kind ?? "agent", q.text ?? "");
    else if (q.cmd === "package") { if (!lead) { lead = q.agent; workers = [...agents.keys()].filter((n) => n !== lead && n !== "guide").slice(0, 2); team(); } makePackage(); }
    else if (q.cmd === "team") { lead = q.agent; workers = [...agents.keys()].filter((n) => n !== lead && n !== "guide"); team(); }
    else if (q.cmd === "add") add(q.name, q.cwd ?? "C:\\code\\" + q.name, [["agent", "Ready."]]);
    else if (q.cmd === "remove") handle({ type: "remove_agent", agent: q.agent });
    else if (q.cmd === "reset") reset();
    else if (q.cmd === "away") {
      // Needs --agents 3. Twelve scripted minutes: web finishes, docs fails, api asks, a new one keeps going.
      shift -= 12 * 60000;
      for (const name of ["web", "docs", "api"]) state(name, "working");
      if (!agents.has("search")) add("search", "C:\\code\\shop-search", [["user", "index the product pages"]]);
      state("search", "working", "reading files");
      shift += 4 * 60000;
      say("web", "user", "make the header sticky"); say("web", "agent", "Done. The header stays at the top while scrolling. One CSS rule changed in header.css."); state("web", "done");
      shift += 3 * 60000;
      say("docs", "user", "build the docs site"); state("docs", "error", "stopped: the build ran out of memory");
      shift += 5 * 60000;
      approval("api");
    }
    else if (["done", "working", "error", "idle"].includes(q.cmd)) state(q.agent, q.cmd, q.text ?? "");
    res.end("ok\n");
    return;
  }
  // The dashboard itself, so its panels can be looked at against scripted agents.
  if (url.pathname === "/") { res.setHeader("content-type", "text/html; charset=utf-8"); res.end(readFileSync(new URL("../public/index.html", import.meta.url))); return; }
  res.end("fake brain\n");
});
const wss = new WebSocketServer({ server, path: "/ws" });
wss.on("connection", (ws) => {
  sockets.add(ws);
  const viewer = { send: (m) => { if (ws.readyState === ws.OPEN) ws.send(JSON.stringify(m)); console.log("-> room:", m.type, m.id ?? "", m.revision ?? "", (m.errors ?? []).join("; ")); } };
  const toOthers = (m) => { for (const other of sockets) if (other !== ws && other.readyState === other.OPEN) other.send(JSON.stringify(m)); };
  ws.on("error", () => {});
  ws.on("close", () => { sockets.delete(ws); forgetRoomViewer(viewer); });
  ws.on("message", (d) => { let m; try { m = JSON.parse(String(d)); } catch { return; } if (m.type === "report") report(ws, m); else if (m.type === "review") review(ws); else if (!studio(m) && !handleRoomMessage(viewer, m, toOthers)) handle(m); console.log("<-", JSON.stringify(m).slice(0, 220)); });
  ws.send(JSON.stringify(snapshot()));
  for (const m of roomsHello()) ws.send(JSON.stringify(m));
  // The cache timer and gauge: the first agent warm, the second in its last third, the third cold.
  [...agents.keys()].forEach((name, i) => ws.send(JSON.stringify({ type: "cache", agent: name, idleSeconds: [300, 2700, 20000][i % 3], keptMinutes: 60, context: [95000, 160000, 300000][i % 3] })));
  if (lead) ws.send(JSON.stringify({ type: "team", lead, workers }));
  if (pack) ws.send(JSON.stringify({ type: "package", package: pack }));
});
startRooms((m) => { for (const ws of sockets) if (ws.readyState === ws.OPEN) ws.send(JSON.stringify(m)); });
server.listen(port, "127.0.0.1", () => console.log("fake brain on", port, "rooms in", process.env.NTHPLACE_HOME));
