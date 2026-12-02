// A smoke test of the demo brain (site/try/fakebrain.js) under node, with no browser:
//
//   node site/try/smoke.mjs
//
// It loads the script as a page would, connects the way the dashboard does, and
// checks: the snapshot and settings arrive; a prompt gets the demo answer;
// an approval is raised, Allow lets the agent carry on and Deny changes its
// course; Stop and the "not in the demo" answers work; nothing used the network.
// Takes about a minute, because the agents' script runs in real time.
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
let fetched = 0;
const sandbox = { setTimeout, clearTimeout, setInterval, clearInterval, console, JSON, Date, Math, Promise, fetch: () => { fetched++; return Promise.reject(new Error("network")); } };
sandbox.window = sandbox;
vm.createContext(sandbox);
vm.runInContext(readFileSync(join(here, "fakebrain.js"), "utf8"), sandbox, { filename: "fakebrain.js" });

const got = [];
const ws = new sandbox.WebSocket("ws://nthplace.com/ws?key=demo");
let opened = false;
ws.onopen = () => { opened = true; };
ws.onmessage = (ev) => got.push(JSON.parse(ev.data));
const send = (m) => ws.send(JSON.stringify(m));
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const failures = [];
const check = (ok, what) => { console.log((ok ? "ok   " : "FAIL ") + what); if (!ok) failures.push(what); };
async function until(test, ms, what, from = 0) {
  const end = Date.now() + ms;
  while (Date.now() < end) { const found = got.slice(from).find(test); if (found) return found; await wait(50); }
  check(false, what + " (timed out)");
  return null;
}
const textOf = (agent) => got.filter((m) => m.type === "output" && m.agent === agent && m.text).map((m) => m.text).join("");

await wait(500);
check(opened && ws.readyState === sandbox.WebSocket.OPEN, "the socket opens");
const snap = got.find((m) => m.type === "snapshot");
check(snap && snap.agents.map((a) => a.name + ":" + a.kind).join(",") === "frontend:claude,api:gemini,tests:kiro", "snapshot has frontend (Claude Code), api (Gemini) and tests (Kiro)");
check(got.some((m) => m.type === "settings" && m.settings.length === 7), "settings arrive");

send({ type: "prompt", agent: "tests", text: "add a login page" });
await until((m) => m.type === "state" && m.agent === "tests" && m.state === "done", 12000, "a prompt is answered");
check(textOf("tests").includes("This is a demo agent") && textOf("tests").includes("Install Nthplace"),"the answer says it is a demo and how to install");

const ask1 = await until((m) => m.type === "state" && m.agent === "frontend" && m.state === "needs_approval", 20000, "frontend asks for approval");
if (ask1) {
  send({ type: "review" });
  const review = await until((m) => m.type === "review" && m.cards.length > 0, 2000, "the review queue shows the request");
  check(review && review.cards[0].kind === "request" && review.cards[0].allowId === "allow-once", "the request card can be allowed");
  send({ type: "approval", agent: "frontend", approvalId: ask1.approvals[0].id, optionId: "allow-once" });
  await until((m) => m.type === "state" && m.agent === "frontend" && m.state === "done", 20000, "frontend finishes after Allow");
  check(textOf("frontend").includes("moon/sun button"), "Allow: frontend carries on with the plan");
}

const ask2 = await until((m) => m.type === "state" && m.agent === "api" && m.state === "needs_approval", 20000, "api asks for approval");
if (ask2) {
  send({ type: "prompt", agent: "api", text: "hello" });
  await until((m) => m.type === "error" && m.agent === "api" && /busy/.test(m.message), 2000, "a busy agent refuses a prompt");
  send({ type: "approval", agent: "api", approvalId: ask2.approvals[0].id, optionId: "reject" });
  await until((m) => m.type === "state" && m.agent === "api" && m.state === "done", 20000, "api finishes after Deny");
  check(textOf("api").includes("OK, no test run") && !textOf("api").includes("All 41 tests pass"), "Deny: api changes course");
}

for (const type of ["add_agent", "restart_brain", "set_setting", "make_room", "new_project", "remove_agent"]) {
  const before = got.length;
  send({ type, agent: "api", name: "x", cwd: "C:\\x", key: "volume", value: 5, text: "x" });
  await wait(150);
  check(got.slice(before).some((m) => m.type === "error" && /demo/.test(m.message)), type + " answers 'not in the demo'");
}
const before = got.length;
send({ type: "report", kind: "usage" });
await wait(150);
check(got.slice(before).some((m) => m.kind === "usage_data") && got.slice(before).some((m) => m.kind === "usage" && /DEMO/.test(m.text)), "usage report and chart data arrive, marked as demo numbers");

// The tests agent answered the prompt above; it starts its own task again a while later.
await until((m) => m.type === "state" && m.agent === "tests" && m.state === "working", 45000, "tests starts its own work", got.length);
send({ type: "cancel", agent: "tests" });
await until((m) => m.type === "state" && m.agent === "tests" && m.state === "idle", 2000, "Stop leaves the agent idle");

check(fetched === 0, "no network request was made");
ws.close();
console.log(failures.length ? `\n${failures.length} failed` : "\nall passed");
process.exit(failures.length ? 1 : 0);
