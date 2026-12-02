import { randomBytes, randomUUID, timingSafeEqual } from "node:crypto";
import { createSocket } from "node:dgram";
import { createServer, type IncomingMessage } from "node:http";
import { readFile } from "node:fs/promises";
import { hostname, networkInterfaces } from "node:os";
import { fileURLToPath } from "node:url";
import { WebSocketServer, type WebSocket } from "ws";
import { Agent, checkAgentSpec } from "./agent.ts";
import { PROTOCOL, type AgentKind, type BrainMessage } from "./protocol.ts";
import { isAgentKind } from "./kinds.ts";
import { boardReport, changesReport } from "./report.ts";
import { reviewCards } from "./review.ts";
import { awayReport } from "./away.ts";
import { answerPackage, isLead, setLead, teamMessages, unsetLead, waitingPackages } from "./team.ts";
import { makeWorkspace, removeWorkspace } from "./workspace.ts";
import { createProject, defaultProjectsFolder, listProjects } from "./newproject.ts";
import { GUIDE, ensureGuide, guideRemoved } from "./guide.ts";
import { isTextSetting, listSettings, listTextSettings, resetSettings, setSetting, textSetting, type SettingValues } from "./settings.ts";
import { forgetSession } from "./sessions.ts";
import { formatToken, normalizeToken } from "./store.ts";
import { forgetRoomViewer, handleRoomMessage, roomsHello, type RoomViewer } from "./rooms.ts";
import { agentUsage, historyText, usageHistory, usageText } from "./usage.ts";
import { freshStart } from "./fresh.ts";
import { meterText, readings } from "./meter.ts";
import { cacheHello } from "./cache.ts";
import { handleStudioMessage } from "./roomstudio.ts";
import { DIR } from "./store.ts";
import { join } from "node:path";

const DASHBOARD = fileURLToPath(new URL("../public/index.html", import.meta.url));
// The web app: the same page the relay serves to a phone (relay/public/index.html).
const WEB_APP = fileURLToPath(new URL("../../relay/public/index.html", import.meta.url));
const DISCOVER = "NTHPLACE_DISCOVER";

export type ServerOptions = {
  port: number;
  // Accept a paired headset over the local network. Off: this machine only.
  lan: boolean;
  // The secret a network viewer must present. Handed to a headset when the
  // user approves its pairing request on this PC.
  token: string;
  // Called after an agent is added or removed, so the list can be saved.
  onAgentsChanged: () => void;
  // Called when a viewer asks for the brain to be restarted.
  onRestart: () => void;
  // The shared settings, changed in place, and a call to save them afterwards.
  settings: SettingValues;
  onSettingsChanged: () => void;
};

// Every connected viewer, and the subset running on this machine. Only local
// viewers (the dashboard) see pairing requests and may answer them.
const sockets = new Set<WebSocket>();
const localSockets = new Set<WebSocket>();
// Each viewer as rooms.ts knows it: something to send a room to.
const roomViewers = new WeakMap<WebSocket, RoomViewer>();

// Parts of the brain that want to see everything sent to viewers (speech).
export const taps: ((msg: BrainMessage) => void)[] = [];

export function broadcast(msg: BrainMessage): void {
  for (const tap of taps) tap(msg);
  const data = JSON.stringify(msg);
  for (const ws of sockets) if (ws.readyState === ws.OPEN) ws.send(data);
}

function broadcastLocal(msg: BrainMessage): void {
  const data = JSON.stringify(msg);
  for (const ws of localSockets) if (ws.readyState === ws.OPEN) ws.send(data);
}

function snapshot(agents: Map<string, Agent>): BrainMessage {
  return {
    type: "snapshot",
    protocol: PROTOCOL,
    agents: [...agents.values()].map((a) => a.snapshot()),
  };
}

function settingsMessage(values: SettingValues): BrainMessage {
  return { type: "settings", settings: listSettings(values), texts: listTextSettings(values) };
}

// The folder new projects are made in: the user's choice, or worked out.
function projectsFolder(values: SettingValues): string {
  return textSetting(values, "projectsFolder") || defaultProjectsFolder();
}

// This machine's addresses on the local network.
export function lanAddresses(): string[] {
  const found: string[] = [];
  for (const list of Object.values(networkInterfaces())) {
    for (const address of list ?? []) {
      if (address.family === "IPv4" && !address.internal) found.push(address.address);
    }
  }
  return found;
}

function isLoopback(req: IncomingMessage): boolean {
  const address = req.socket.remoteAddress ?? "";
  return address === "127.0.0.1" || address === "::1" || address === "::ffff:127.0.0.1";
}

function remoteAddress(req: IncomingMessage): string {
  return (req.socket.remoteAddress ?? "unknown").replace(/^::ffff:/, "");
}

// Repeated failures from one address lock it out for a while. Two separate
// tallies: wrong secrets (so the secret cannot be guessed) and pairing requests
// the user declined (so a device cannot nag). They are kept apart on purpose:
// a headset holding an out-of-date secret must still be able to ask to pair.
const MAX_FAILURES = 8;
const LOCKOUT_MS = 10 * 60 * 1000;
type Tally = Map<string, { count: number; until: number }>;
const wrongSecrets: Tally = new Map();
const declinedPairings: Tally = new Map();

function lockedOut(tally: Tally, address: string): boolean {
  const entry = tally.get(address);
  if (!entry) return false;
  if (entry.until && Date.now() > entry.until) {
    tally.delete(address);
    return false;
  }
  return entry.count >= MAX_FAILURES;
}

function recordFailure(tally: Tally, address: string): void {
  const entry = tally.get(address) ?? { count: 0, until: 0 };
  entry.count++;
  if (entry.count >= MAX_FAILURES) entry.until = Date.now() + LOCKOUT_MS;
  tally.set(address, entry);
}

function tokenMatches(given: string | null | undefined, expected: string): boolean {
  if (!given) return false;
  const a = Buffer.from(normalizeToken(given));
  const b = Buffer.from(expected);
  return a.length === b.length && timingSafeEqual(a, b);
}

// A headset that has asked to be paired and is waiting for the user's answer.
type PairRequest = {
  id: string;
  ws: WebSocket;
  address: string;
  device: string;
  number: string;
  timer: NodeJS.Timeout;
};
const PAIR_TIMEOUT_MS = 2 * 60 * 1000;
const pairRequests = new Map<string, PairRequest>();

function pairRequestMessage(r: PairRequest): BrainMessage {
  return { type: "pair_request", id: r.id, device: r.device, number: r.number, address: r.address };
}

function finishPairRequest(id: string, result: { ok: boolean; token?: string; reason?: string }): void {
  const request = pairRequests.get(id);
  if (!request) return;
  pairRequests.delete(id);
  clearTimeout(request.timer);
  if (request.ws.readyState === request.ws.OPEN) {
    request.ws.send(JSON.stringify({ type: "pair_result", ...result }));
    request.ws.close();
  }
  broadcastLocal({ type: "pair_closed", id });
}

// Starts an agent and tells everyone. Used for agents the user adds and for
// workers a lead starts.
// The relay this brain is connected to, if any (see relay.ts).
let relayForViewers: string | null = null;
export function setRelayForViewers(url: string | null): void {
  relayForViewers = url;
}

export function createAgent(agents: Map<string, Agent>, options: Pick<ServerOptions, "onAgentsChanged">, name: string, folder: string, ownCopy: boolean, chosen?: Record<string, string>, kind: AgentKind = "claude"): Agent {
  const spec = checkAgentSpec(name, folder, agents.keys(), kind);
  // The model and effort to start with, when the caller has a preference.
  if (chosen) spec.options = chosen;
  // A worker gets its own copy of the repository, on its own branch, so it
  // cannot overwrite what other agents are doing.
  if (ownCopy) spec.cwd = makeWorkspace(spec.name, spec.cwd).folder;
  const agent = new Agent(spec, broadcast);
  agents.set(spec.name, agent);
  console.log(`  starting ${agent.name} (${agent.kind}) in ${agent.cwd}`);
  void agent.start();
  options.onAgentsChanged();
  // The set of agents changed, so every viewer gets a fresh snapshot.
  broadcast(snapshot(agents));
  return agent;
}

// Stops an agent for good and clears its copy away. Used when the user removes
// one, and when a room being made is thrown away.
export function removeAgent(agents: Map<string, Agent>, options: Pick<ServerOptions, "onAgentsChanged">, agent: Agent): void {
  agent.stop();
  // Removing an agent ends its conversation for good.
  forgetSession(agent.name);
  agents.delete(agent.name);
  if (agent.name === GUIDE) guideRemoved(); // the user's choice; it stays away until asked back
  console.log(`  removed ${agent.name}`);
  options.onAgentsChanged();
  broadcast(snapshot(agents));
  if (agent.workspace) {
    const workspace = agent.workspace;
    // Once the agent's program has let go of the folder, clear its copy away,
    // unless that would lose work.
    let attempts = 0;
    const clear = () => {
      const result = removeWorkspace(workspace);
      // The agent's program can take a few seconds to let go of the folder.
      if (!result.removed && result.reason === "the folder is still in use" && ++attempts < 6) return void setTimeout(clear, 2500);
      if (!result.removed) broadcast({ type: "error", message: `Kept ${agent.name}'s copy of the code in ${workspace.folder} because ${result.reason}.` });
    };
    setTimeout(clear, 2500);
  }
}

export function startServer(agents: Map<string, Agent>, options: ServerOptions): Promise<void> {
  const { port, lan, token } = options;
  const allowedHosts = new Set([`127.0.0.1:${port}`, `localhost:${port}`]);
  const allowedOrigins = new Set([...allowedHosts].map((h) => `http://${h}`));

  // The brain can run agents and approve their actions, so who may talk to it
  // is strict. There are two ways in:
  //
  //  1. From this machine. Checking Host blocks DNS rebinding; checking Origin
  //     stops other websites open in the browser from connecting.
  //  2. From the local network, only when started with --lan, only for the
  //     WebSocket, only with the secret, and never from a browser. A headset
  //     gets the secret by asking to pair and the user clicking Allow here.
  const hostOk = (req: IncomingMessage) => allowedHosts.has(req.headers.host ?? "");
  const originOk = (req: IncomingMessage) =>
    req.headers.origin === undefined || allowedOrigins.has(req.headers.origin);
  const localOk = (req: IncomingMessage) => isLoopback(req) && hostOk(req) && originOk(req);

  // Being on this PC is not enough to be let in: a command run by an agent is
  // on this PC too, and could otherwise connect and answer its own approval
  // requests. The dashboard proves itself with a key built into the page each
  // time the brain starts; any other program must present the brain's secret.
  // (A program running as the same Windows user could still dig either out, so
  // commands that can run code or use the network are never auto-approved.)
  const pageKey = randomBytes(16).toString("hex");

  const http = createServer(async (req, res) => {
    // The dashboard and the pairing details are only ever served to this machine.
    if (!isLoopback(req) || !hostOk(req)) {
      res.writeHead(403).end("forbidden");
      return;
    }
    if (req.method === "GET" && (req.url === "/" || req.url === "/index.html")) {
      try {
        const html = await readFile(DASHBOARD);
        res.writeHead(200, {
          "content-type": "text/html; charset=utf-8",
          "cache-control": "no-store",
        });
        res.end(html.toString("utf8").replace("__NTHPLACE_PAGE_KEY__", pageKey));
      } catch {
        res.writeHead(500).end("dashboard file missing");
      }
      return;
    }
    if (req.method === "GET" && (req.url === "/app" || req.url === "/app/")) {
      try {
        const html = await readFile(WEB_APP);
        res.writeHead(200, { "content-type": "text/html; charset=utf-8", "cache-control": "no-store" });
        res.end(html.toString("utf8").replace("__NTHPLACE_PAGE_KEY__", pageKey));
      } catch {
        res.writeHead(404).end("the web app is not in this copy of Nthplace");
      }
      return;
    }
    if (req.method === "GET" && req.url === "/pairing") {
      // `relay` and `code` let the web app on this PC say how to open it on a phone.
      // Served to this machine only, like the dashboard, which can already do anything.
      const body = { lan, port, addresses: lan ? lanAddresses() : [], relay: relayForViewers, code: relayForViewers ? formatToken(token) : null };
      res.writeHead(200, { "content-type": "application/json", "cache-control": "no-store" });
      res.end(JSON.stringify(body));
      return;
    }
    res.writeHead(404).end("not found");
  });
  // A client that resets its connection must never take the brain down.
  http.on("clientError", (_error, socket) => socket.destroy());

  const wss = new WebSocketServer({ noServer: true, maxPayload: 1024 * 1024 });

  http.on("upgrade", (req, socket, head) => {
    socket.on("error", () => {});
    const reject = (status: string) => socket.end(`HTTP/1.1 ${status}\r\n\r\n`);
    let url: URL;
    try {
      url = new URL(req.url ?? "", "http://brain");
    } catch {
      return reject("400 Bad Request");
    }
    const fromNetwork = lan && !isLoopback(req) && req.headers.origin === undefined;
    const address = remoteAddress(req);

    // A headset asking to be paired. It gets nothing until the user says yes.
    if (url.pathname === "/pair") {
      if (!fromNetwork) return reject("403 Forbidden");
      if (lockedOut(declinedPairings, address)) return reject("429 Too Many Requests");
      for (const pending of pairRequests.values()) {
        if (pending.address === address) finishPairRequest(pending.id, { ok: false, reason: "replaced by a newer request" });
      }
      if (pairRequests.size >= 5) return reject("429 Too Many Requests");
      wss.handleUpgrade(req, socket, head, (ws) => {
        ws.on("error", () => {});
        const giveUp = setTimeout(() => ws.close(), 10_000);
        ws.once("message", (data) => {
          clearTimeout(giveUp);
          let request: { type?: unknown; device?: unknown; number?: unknown };
          try {
            request = JSON.parse(String(data));
          } catch {
            return ws.close();
          }
          if (request.type !== "pair_request" || typeof request.number !== "string" || !/^\d{4}$/.test(request.number)) {
            return ws.close();
          }
          const device =
            typeof request.device === "string" ? request.device.replace(/[^\w .-]/g, "").slice(0, 40) || "headset" : "headset";
          const id = randomUUID();
          const pair: PairRequest = {
            id,
            ws,
            address,
            device,
            number: request.number,
            timer: setTimeout(() => finishPairRequest(id, { ok: false, reason: "nobody answered on the PC" }), PAIR_TIMEOUT_MS),
          };
          pairRequests.set(id, pair);
          ws.on("close", () => finishPairRequest(id, { ok: false, reason: "closed" }));
          console.log(`  ${device} at ${address} asks to pair (number ${pair.number}). Answer on the dashboard.`);
          broadcastLocal(pairRequestMessage(pair));
        });
      });
      return;
    }

    if (url.pathname !== "/ws") return reject("404 Not Found");

    const header = req.headers["x-nthplace-token"] ?? req.headers["x-orrery-token"]; // the old name, from before the rename
    const given = (typeof header === "string" ? header : null) ?? url.searchParams.get("token");
    const onThisPc = localOk(req);
    // Only the dashboard counts as "the PC" for answering pairing requests.
    const local = onThisPc && url.searchParams.get("key") === pageKey;
    let source = local ? "the dashboard" : "";
    let allowed = local;
    if (!allowed && onThisPc && tokenMatches(given, token)) {
      allowed = true;
      source = "an app on this PC";
    }
    if (!allowed && onThisPc) console.log("  refused a program on this PC that did not identify itself");
    if (!allowed && fromNetwork) {
      if (lockedOut(wrongSecrets, address)) return reject("429 Too Many Requests");
      if (tokenMatches(given, token)) {
        allowed = true;
        source = `the headset at ${address}`;
        wrongSecrets.delete(address);
        console.log(`  headset connected from ${address}`);
      } else {
        recordFailure(wrongSecrets, address);
        console.log(`  refused a connection from ${address} (${given ? "wrong" : "no"} secret)`);
      }
    }
    if (!allowed) return reject("403 Forbidden");

    wss.handleUpgrade(req, socket, head, (ws) => {
      sockets.add(ws);
      if (local) localSockets.add(ws);
      const roomViewer: RoomViewer = {
        send: (message) => {
          if (ws.readyState === ws.OPEN) ws.send(JSON.stringify(message));
        },
      };
      roomViewers.set(ws, roomViewer);
      const drop = () => {
        sockets.delete(ws);
        localSockets.delete(ws);
        forgetRoomViewer(roomViewer);
      };
      ws.on("close", drop);
      ws.on("error", drop);
      ws.on("message", (data) => handle(ws, String(data), agents, options, local, source));
      ws.send(JSON.stringify(snapshot(agents)));
      ws.send(JSON.stringify(settingsMessage(options.settings)));
      for (const message of teamMessages()) ws.send(JSON.stringify(message));
      for (const message of roomsHello()) ws.send(JSON.stringify(message));
      for (const message of cacheHello()) ws.send(JSON.stringify(message));
      // A headset remembers this and uses it when it cannot reach the PC directly.
      if (relayForViewers) ws.send(JSON.stringify({ type: "relay", url: relayForViewers }));
      if (local) for (const pending of pairRequests.values()) ws.send(JSON.stringify(pairRequestMessage(pending)));
    });
  });

  // Lets a headset on the same network find this PC without typing an address.
  // The reply names the PC and the port, nothing more.
  if (lan) {
    const udp = createSocket({ type: "udp4", reuseAddr: true });
    udp.on("error", (e) => console.error(`  headset discovery is off: ${e.message}`));
    udp.on("message", (message, from) => {
      // A headset app from before the rename calls by the old name and looks for
      // the old field in the answer, so both are understood and both are sent.
      const call = message.toString("utf8").trim();
      if (call !== DISCOVER && call !== "ORRERY_DISCOVER") return;
      udp.send(JSON.stringify({ nthplace: 1, orrery: 1, port, name: hostname() }), from.port, from.address);
    });
    udp.bind(port);
  }

  return new Promise((resolve, reject) => {
    http.once("error", reject);
    http.listen(port, lan ? "0.0.0.0" : "127.0.0.1", () => resolve());
  });
}

function handle(ws: WebSocket, raw: string, agents: Map<string, Agent>, options: ServerOptions, local: boolean, source: string): void {
  const fail = (message: string, agent?: string) => {
    const msg: BrainMessage = agent ? { type: "error", message, agent } : { type: "error", message };
    if (ws.readyState === ws.OPEN) ws.send(JSON.stringify(msg));
  };

  let msg: Record<string, unknown>;
  try {
    msg = JSON.parse(raw);
  } catch {
    return fail("message is not valid JSON");
  }
  if (!msg || typeof msg !== "object") return fail("message must be an object");

  try {
    // The user's answer to a headset's pairing request. Only a viewer on this
    // machine may give it: a paired headset cannot let another device in.
    if (msg.type === "pair_answer") {
      if (!local) return fail("pairing can only be answered on the PC");
      if (typeof msg.id !== "string" || typeof msg.allow !== "boolean") return fail("pair_answer needs id and allow");
      const request = pairRequests.get(msg.id);
      if (!request) return fail("that pairing request is no longer waiting");
      if (msg.allow) {
        console.log(`  paired ${request.device} at ${request.address}`);
        wrongSecrets.delete(request.address); // it holds the right secret from now on
        finishPairRequest(request.id, { ok: true, token: options.token });
      } else {
        recordFailure(declinedPairings, request.address);
        finishPairRequest(request.id, { ok: false, reason: "declined on the PC" });
      }
      return;
    }

    // Shared settings. Any viewer may change them; everyone is told the result.
    // The exception is a setting in words: it says where on this PC the brain
    // writes, so only a viewer on this PC may change it.
    if (msg.type === "set_setting" || msg.type === "reset_settings") {
      if (msg.type === "set_setting" && isTextSetting(msg.key) && !local) return fail("that setting can only be changed on the PC, from the dashboard");
      if (msg.type === "reset_settings") resetSettings(options.settings);
      else if (!setSetting(options.settings, msg.key, msg.value)) return;
      options.onSettingsChanged();
      broadcast(settingsMessage(options.settings));
      return;
    }

    // The user's one answer to a package from the lead.
    if (msg.type === "package_answer") {
      if (typeof msg.id !== "string" || typeof msg.approve !== "boolean") return fail("package_answer needs id and approve");
      const problem = answerPackage(msg.id, msg.approve, typeof msg.note === "string" ? msg.note : "");
      if (problem) fail(problem);
      else console.log(`  package ${msg.id} ${msg.approve ? "approved" : "rejected"} from ${source}`);
      return;
    }

    // The review queue: what waits for the user, as cards (review.ts). Read only.
    if (msg.type === "review") {
      if (ws.readyState === ws.OPEN) ws.send(JSON.stringify({ type: "review", cards: reviewCards(agents, waitingPackages()) }));
      return;
    }

    // The user asked, from the dashboard or the headset, to restart the brain.
    if (msg.type === "restart_brain") {
      console.log("  restart requested");
      broadcast({ type: "error", message: "Nthplace is restarting. Agents keep their conversations." });
      setTimeout(() => options.onRestart(), 400);
      return;
    }

    // A read-only report for a menu. It goes back only to the viewer that asked.
    if (msg.type === "report") {
      const reply = (report: { kind: string; title: string; text: string }) => {
        if (ws.readyState === ws.OPEN) ws.send(JSON.stringify({ type: "report", kind: report.kind, title: report.title, text: report.text }));
      };
      if (msg.kind === "folders") {
        // The projects on this PC, for choosing where a new agent works: one per
        // line, "name<TAB>path<TAB>note".
        const inUse = [...agents.values()].filter((a) => a.name !== GUIDE && !a.workspace).map((a) => a.cwd);
        const text = listProjects(inUse, textSetting(options.settings, "projectsFolder")).map((f) => `${f.name}\t${f.path}\t${f.inUse ? "in use" : ""}`).join("\n");
        reply({ kind: "folders", title: "Projects", text });
      } else if (msg.kind === "projects_folder") {
        // Where a new project would be made.
        reply({ kind: "projects_folder", title: "Folder for new projects", text: projectsFolder(options.settings) });
      } else if (msg.kind === "board") {
        reply(boardReport(agents));
      } else if (msg.kind === "away") {
        // What changed while the user was not looking (away.ts).
        reply(awayReport([...agents.values()].map((a) => a.snapshot()), waitingPackages(), msg.away_seconds));
      } else if (msg.kind === "usage") {
        // Tokens used by each agent, read from the agents' own conversation files (usage.ts).
        const teams = teamMessages().flatMap((m) => (m.type === "team" ? (m.teams ?? [{ lead: m.lead, workers: m.workers }]) : []));
        const used = [...agents.values()].map((a) => agentUsage(a.name, a.sessionId, undefined, undefined, a.kind));
        // Over time: every conversation kept for the folders these agents work in or came from.
        const history = usageHistory({
          agents: [...agents.values()].map((a) => ({ name: a.name, sessionId: a.sessionId, kind: a.kind, folders: [a.cwd, ...(a.workspace ? [a.workspace.home] : [])] })),
          workFolder: join(DIR, "work"),
          ownFolders: [join(DIR, "guide")],
          named: { [join(DIR, "gatekeeper")]: "gatekeeper" },
          ledgerFile: join(DIR, "usage.json"),
        });
        reply({ kind: "usage", title: "Tokens used", text: meterText(readings()) + "\n\n" + usageText(used, teams.filter((t) => t.lead)) + "\n\n" + historyText(history) });
        // The same days as numbers, for a viewer that draws them.
        reply({ kind: "usage_data", title: "Tokens used", text: JSON.stringify(history) });
      } else if (msg.kind === "changes") {
        const target = typeof msg.agent === "string" ? agents.get(msg.agent) : undefined;
        if (!target) reply({ kind: "changes", title: "Changes", text: "Look at an agent first, so the brain knows whose folder to show." });
        else void changesReport(target).then(reply);
      } else {
        fail("unknown report");
      }
      return;
    }

    // A new, empty project. Only a viewer can ask: this is reached only from a
    // viewer's own connection, and nothing an agent writes (the guide's and a
    // lead's "@" lines included) is turned into this message, because a folder
    // made on an agent's word would skip the approvals. See newproject.ts.
    if (msg.type === "new_project") {
      const name = typeof msg.name === "string" ? msg.name : "";
      const result = createProject(projectsFolder(options.settings), msg.name);
      const answer: BrainMessage = "path" in result
        ? { type: "project", ok: true, name, path: result.path, message: "" }
        : { type: "project", ok: false, name, path: "", message: result.problem };
      if ("path" in result) console.log(`  new project ${result.path}, asked for by ${source}`);
      if (ws.readyState === ws.OPEN) ws.send(JSON.stringify(answer));
      return;
    }

    if (msg.type === "guide") {
      ensureGuide(true);
      return;
    }

    // Rooms: asking for a recipe, watching the draft, a headset's report on a
    // room it built. None of these can change anything on this PC.
    const roomViewer = roomViewers.get(ws);
    if (roomViewer) {
      const toOthers = (message: Record<string, unknown>) => {
        const data = JSON.stringify(message);
        for (const other of sockets) if (other !== ws && other.readyState === other.OPEN) other.send(data);
      };
      if (handleRoomMessage(roomViewer, msg, toOthers)) return;
    }
    // Making, keeping, throwing away and removing rooms: the user's own presses.
    if (handleStudioMessage(msg, (message) => fail(message))) return;

    // Adding an agent also does not name an existing agent.
    if (msg.type === "add_agent") {
      if (typeof msg.name !== "string" || typeof msg.cwd !== "string" || !msg.cwd.trim()) {
        return fail("add_agent needs a name and a folder");
      }
      const kind = msg.kind === undefined ? "claude" : msg.kind;
      if (!isAgentKind(kind)) return fail(`unknown agent program "${String(kind)}"`);
      // A lead's brief and its judging of workers' requests were only tried
      // with Claude Code, so for now a lead is Claude Code.
      if (msg.role === "lead" && kind !== "claude") return fail("for now a lead must be a Claude Code agent");
      const agent = createAgent(agents, options, msg.name, msg.cwd.trim(), msg.own_copy === true, undefined, kind);
      // A lead works in the main code (it changes nothing itself) and is told how to run a team.
      if (msg.role === "lead") setLead(agent.name, true);
      return;
    }

    if (typeof msg.agent !== "string") return fail("missing agent name");
    const agent = agents.get(msg.agent);
    if (!agent) return fail(`no agent named ${msg.agent}`);

    switch (msg.type) {
      case "prompt": {
        if (typeof msg.text !== "string" || !msg.text.trim()) return fail("prompt text is empty", agent.name);
        agent.prompt(msg.text);
        break;
      }
      case "approval": {
        if (typeof msg.approvalId !== "string" || typeof msg.optionId !== "string") {
          return fail("approval needs approvalId and optionId", agent.name);
        }
        agent.resolveApproval(msg.approvalId, msg.optionId);
        console.log(`  ${agent.name}: a request was answered from ${source}`);
        break;
      }
      case "set_lead":
        // Choosing a lead again stops it being a lead. Other leads are not touched.
        if (isLead(agent.name)) unsetLead(agent.name);
        else setLead(agent.name, true);
        break;
      case "cancel":
        agent.cancel();
        break;
      case "fresh_start": {
        // Put its long conversation away and carry on in a new one, from a note it writes itself.
        // `how`: "ask" the agent for its note, or make it from the "record". Left out, the brain
        // asks only an agent whose stored conversation is still fresh, so asking is cheap.
        const problem = freshStart(agent.name, msg.how === "ask" || msg.how === "record" ? msg.how : undefined);
        if (problem) return fail(problem, agent.name);
        console.log(`  ${agent.name}: a fresh start was asked for from ${source}`);
        break;
      }
      case "set_option": {
        if (typeof msg.id !== "string" || typeof msg.value !== "string") {
          return fail("set_option needs id and value", agent.name);
        }
        agent
          .setOption(msg.id, msg.value)
          .then(() => options.onAgentsChanged())
          .catch((e) => fail(e instanceof Error ? e.message : String(e), agent.name));
        break;
      }
      case "remove_agent":
        removeAgent(agents, options, agent);
        break;
      default:
        fail(`unknown message type ${String(msg.type)}`, agent.name);
    }
  } catch (e) {
    fail(e instanceof Error ? e.message : String(e), typeof msg.agent === "string" ? msg.agent : undefined);
  }
}
