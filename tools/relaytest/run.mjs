// Proves the headset's C# encryption and the brain's TypeScript encryption
// agree: starts a real relay and a real (temporary, empty) brain on this PC,
// then runs a stand-in headset built from body/Assets/Scripts/RelayCrypto.cs.
//
//   node tools/relaytest/run.mjs        (needs the .NET SDK)
import { spawn, spawnSync } from "node:child_process";
import { mkdtempSync, readFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const root = join(here, "..", "..");
const RELAY = 8792, BRAIN = 4490;
const home = mkdtempSync(join(tmpdir(), "nthplace-relaytest-"));
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const children = [];
const start = (cwd, args, env) => { const c = spawn(process.execPath, args, { cwd, env: { ...process.env, ...env }, stdio: ["ignore", "pipe", "pipe"] }); c.out = ""; c.stdout.on("data", (d) => (c.out += d)); c.stderr.on("data", (d) => (c.out += d)); children.push(c); return c; };

start(join(root, "relay"), ["server.mjs"], { PORT: String(RELAY) });
const brain = start(join(root, "brain"), ["src/index.ts", "--quiet", "--no-guide", "--port", String(BRAIN), "--relay", `ws://127.0.0.1:${RELAY}`], { NTHPLACE_HOME: home });
for (let i = 0; i < 40 && !brain.out.includes("relay: connected"); i++) await sleep(250);
if (!brain.out.includes("relay: connected")) { console.log("FAIL the brain did not reach the relay\n" + brain.out.slice(-400)); for (const c of children) c.kill(); process.exit(1); }
const secret = JSON.parse(readFileSync(join(home, "config.json"), "utf8")).token;

const run = spawnSync("dotnet", ["run", "--project", here, "--", `ws://127.0.0.1:${RELAY}`, secret], { encoding: "utf8" });
console.log((run.stdout || "").trim());
if (run.status !== 0) console.log((run.stderr || "").trim().slice(-600));
await sleep(300);
console.log(brain.out.includes("the headset connected from outside") ? "ok   the brain accepted the C# headset's proof" : "FAIL the brain did not accept the C# headset");
for (const c of children) c.kill();
process.exit(run.status === 0 && brain.out.includes("the headset connected from outside") ? 0 : 1);
