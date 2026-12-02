import { Agent, checkAgentSpec, type AgentSpec } from "./agent.ts";
import { broadcast, createAgent, lanAddresses, removeAgent, setRelayForViewers, startServer, taps } from "./server.ts";
import { startStudio } from "./roomstudio.ts";
import { askLead, isLead, leadBriefText, startTeam, teamBusy, teamLines } from "./team.ts";
import { agentUsage, isWarm } from "./usage.ts";
import { startGuide } from "./guide.ts";
import { relayAddress, startRelay } from "./relay.ts";
import { startSpeech } from "./speech.ts";
import { startAway } from "./away.ts";
import { startRooms } from "./rooms.ts";
import { freshStart, startFresh } from "./fresh.ts";
import { startModels } from "./models.ts";
import { startMeter } from "./meter.ts";
import { startCache } from "./cache.ts";
import { stopGate } from "./gate.ts";
import { initReview, stopReview } from "./review.ts";
import type { BrainMessage } from "./protocol.ts";
import { isAgentKind } from "./kinds.ts";
import { TRYING, loadConfig, saveConfig } from "./store.ts";

const USAGE = `Usage: npm start -- [--port 4477] [--lan] [name=folder ...]

Each name=folder starts one Claude agent working in that folder, e.g.
  npm start -- backend=C:\\code\\api frontend=C:\\code\\web
With no agents given, the agents from last time are started again.

--quiet agents do not speak.
--ask-everything
        ask the user about every request. Without it, an agent working in its
        own copy of a repository may change files there and run read-only
        commands unasked.
--full-agents
        give agents your whole Claude Code setup (your skills, plugins and
        connectors). Without it an agent is a blank tool for code: the
        project's own files and nine tools, and a much smaller start.
--try-agents
        allow Gemini CLI and Kiro agents before they have passed Nthplace's
        safety check (see src/kinds.ts).
--lan   also accept a paired headset over your local network (Wi-Fi).
        Without it, only programs on this PC can connect.`;

function parseArgs(argv: string[]): { port: number; lan: boolean; specs: AgentSpec[]; relay: string | null } {
  let port = 4477;
  let lan = false;
  let relay: string | null = null;
  const specs: AgentSpec[] = [];
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i]!;
    if (arg === "--help" || arg === "-h") {
      console.log(USAGE);
      process.exit(0);
    }
    if (arg === "--quiet") continue; // agents do not speak
    if (arg === "--no-guide") continue; // start without the guide agent
    if (arg === "--no-meter") continue; // take no readings of the plan's meter
    if (arg === "--full-agents") {
      Agent.fullSetup = true; // agents get the user's own skills, plugins and connectors, as before
      continue;
    }
    if (arg === "--try-agents") {
      Agent.tryNewKinds = true; // agent programs that have not passed the safety check may start (kinds.ts)
      continue;
    }
    if (arg === "--ask-everything") {
      Agent.rulesEnabled = false; // every request goes to the user, even from a worker in its own copy
      continue;
    }
    if (arg === "--lan") {
      lan = true;
      continue;
    }
    if (arg === "--relay") {
      relay = argv[++i] ?? "";
      if (!relay.startsWith("ws://") && !relay.startsWith("wss://")) throw new Error("--relay needs an address that starts with ws:// or wss://");
      continue;
    }
    if (arg === "--port") {
      port = Number(argv[++i]);
      if (!Number.isInteger(port) || port < 1 || port > 65535) throw new Error("bad --port value");
      continue;
    }
    const eq = arg.indexOf("=");
    if (eq < 1) throw new Error(`expected name=folder, got "${arg}"`);
    specs.push(checkAgentSpec(arg.slice(0, eq), arg.slice(eq + 1), specs.map((s) => s.name)));
  }
  return { port, lan, specs, relay };
}

let parsed;
try {
  parsed = parseArgs(process.argv.slice(2));
} catch (e) {
  console.error(`${e instanceof Error ? e.message : e}\n\n${USAGE}`);
  process.exit(1);
}
const { port, lan } = parsed;
const relayFlag = parsed.relay;
let { specs } = parsed;

const config = loadConfig();

// No agents on the command line: bring back the ones from last time.
if (specs.length === 0) {
  for (const saved of config.agents) {
    try {
      const spec = checkAgentSpec(saved.name, saved.cwd, specs.map((s) => s.name), isAgentKind(saved.kind) ? saved.kind : "claude");
      // The model and other options chosen for this agent last time.
      const chosen = saved.options && typeof saved.options === "object" ? Object.entries(saved.options) : [];
      spec.options = Object.fromEntries(chosen.filter(([, v]) => typeof v === "string"));
      specs.push(spec);
    } catch (e) {
      console.error(`  not restoring agent "${saved.name}": ${e instanceof Error ? e.message : e}`);
    }
  }
}

const agents = new Map(specs.map((spec) => [spec.name, new Agent(spec, broadcast)]));

function saveAgents(): void {
  config.agents = [...agents.values()].map((a) => ({ name: a.name, cwd: a.cwd, kind: a.kind, options: a.chosenOptions }));
  saveConfig(config);
}
saveAgents();

// A slider being dragged changes a setting many times a second, so the file is
// written once things settle.
let settingsTimer: NodeJS.Timeout | undefined;
function saveSettingsSoon(): void {
  clearTimeout(settingsTimer);
  settingsTimer = setTimeout(() => saveConfig(config), 400);
}

const serverOptions = {
  port,
  lan,
  token: config.token,
  settings: config.settings,
  onAgentsChanged: saveAgents,
  onRestart: () => {
    if (settingsTimer) saveConfig(config);
    for (const agent of agents.values()) agent.stop();
    // The supervisor (supervise.mjs, started by Nthplace.cmd) sees this code and
    // starts the brain again. Run by hand, the brain just stops.
    process.exit(75);
  },
  onSettingsChanged: saveSettingsSoon,
};
await startServer(agents, serverOptions);
initReview(() => broadcast({ type: "review_changed" }));

// Keeps the list behind "while you were out": what finished, failed or arrived.
startAway((name) => agents.get(name)?.snapshot(), taps);

// Rooms: the library of recipes, and the draft a room is being written in.
startRooms((message) => broadcast(message as BrainMessage));

// The room designer: "make a room" starts an agent that writes one while the user watches (roomstudio.ts).
startStudio(
  {
    agents,
    createAgent: (name, folder, ownCopy, chosen) => createAgent(agents, serverOptions, name, folder, ownCopy, chosen),
    removeAgent: (name) => {
      const agent = agents.get(name);
      if (agent) removeAgent(agents, serverOptions, agent);
    },
    tell: (message) => broadcast({ type: "error", message }),
  },
  taps,
);

// The team: a lead that hands tasks to workers, clears their harmless requests
// and bundles what needs the user into one package.
startTeam({ agents, send: broadcast, spawnWorker: (name, folder, chosen) => createAgent(agents, serverOptions, name, folder, true, chosen) }, taps);
Agent.askLead = askLead;

// The Fable watch: moves leads to the next model down when the week's limit for the top one is nearly used (models.ts).
startModels({
  agents,
  isLead,
  teamBusy,
  freshStart,
  tell: (message, agent) => broadcast(agent ? { type: "error", message, agent } : { type: "error", message }),
});

// The cache timer: tells viewers how long each agent's conversation stays cheap to prompt.
startCache(agents, broadcast, taps);

// The plan's own meter, read once an hour beside what was used (meter.ts). No tokens.
if (!process.argv.includes("--no-meter") && !TRYING) startMeter();

// A fresh start: an agent writes itself a handoff note and carries on in a new,
// short conversation (fresh.ts). Workers get theirs between tasks, from team.ts.
startFresh(
  {
    agents,
    leadBrief: (name) => (isLead(name) ? leadBriefText() : null),
    teamBusy,
    teamLines: (name) => (isLead(name) ? teamLines(name) : []),
    // Still within the time its stored conversation is kept, so one more reply is cheap.
    warm: (name) => {
      const agent = agents.get(name);
      const used = agentUsage(name, agent?.sessionId, undefined, undefined, agent?.kind);
      return used.found && isWarm(used.lastAt, used.keptMinutes);
    },
    tell: (message, agent) => broadcast(agent ? { type: "error", message, agent } : { type: "error", message }),
  },
  taps,
);

console.log(`Nthplace brain: http://127.0.0.1:${port}  (WebSocket at ws://127.0.0.1:${port}/ws)`);
if (lan) {
  const addresses = lanAddresses();
  console.log("");
  console.log("  Headsets on this network can ask to pair. Open Nthplace in the headset, then");
  console.log("  click Allow on the dashboard when its number matches the one in the headset.");
  console.log(`  This PC: ${addresses.join(", ") || "no network address found"}`);
  console.log("");
} else {
  console.log("  This PC only. Start with --lan to pair a headset over Wi-Fi.");
}
if (!process.argv.includes("--quiet")) startSpeech(broadcast, taps);

// With a relay address, a paired headset can reach this PC from anywhere (docs/relay.md).
const relayUrl = relayAddress(relayFlag);
if (relayUrl) {
  startRelay(relayUrl, config.token, port);
  setRelayForViewers(relayUrl);
}

// The guide helps the user get going: it knows the projects on this PC and starts agents in them.
if (!process.argv.includes("--no-guide")) startGuide({ agents, send: broadcast, startAgent: (name, folder, chosen) => createAgent(agents, serverOptions, name, folder, false, chosen) }, taps);
if (agents.size === 0) console.log("  No agents yet. Add one from the dashboard.");
for (const agent of agents.values()) {
  console.log(`  starting ${agent.name} (${agent.kind}) in ${agent.cwd}`);
  void agent.start();
}

function shutdown(): void {
  stopGate();
  stopReview();
  if (settingsTimer) saveConfig(config);
  for (const agent of agents.values()) agent.stop();
  process.exit(0);
}
process.on("SIGINT", shutdown);
process.on("SIGTERM", shutdown);
