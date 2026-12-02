// Starts an agent program in ACP mode and prints what it says about itself:
// its capabilities and sign-in methods, then (if signed in) a new session's
// modes and options. Sends no prompt, so it costs nothing and changes nothing.
//
//   node test/acpprobe.mjs gemini --acp
//   node test/acpprobe.mjs kiro-cli acp --agent-engine=v3
import { spawn } from "node:child_process";
import { mkdtempSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { Readable, Writable } from "node:stream";
import { client, methods, ndJsonStream, PROTOCOL_VERSION } from "@agentclientprotocol/sdk";

const [command, ...args] = process.argv.slice(2);
if (!command) {
  console.error("usage: node test/acpprobe.mjs <program> [args...]");
  process.exit(1);
}
const cwd = mkdtempSync(join(tmpdir(), "nthplace-probe-"));
const child = spawn(command, args, { cwd, stdio: ["pipe", "pipe", "pipe"], shell: process.platform === "win32" });
child.stderr.setEncoding("utf8");
child.stderr.on("data", (d) => process.stderr.write(`[stderr] ${d}`));
const stream = ndJsonStream(Writable.toWeb(child.stdin), Readable.toWeb(child.stdout));
const app = client({ name: "nthplace-probe" }).onRequest(methods.client.session.requestPermission, () => ({ outcome: { outcome: "cancelled" } }));
const conn = app.connect(stream);
const timer = setTimeout(() => { console.error("no answer in 60 s"); child.kill(); process.exit(1); }, 60_000);
try {
  const init = await conn.agent.request(methods.agent.initialize, {
    protocolVersion: PROTOCOL_VERSION,
    clientCapabilities: {},
    clientInfo: { name: "nthplace-probe", version: "0.0.0" },
  });
  console.log("INITIALIZE", JSON.stringify(init, null, 2));
  try {
    const session = await conn.agent.request(methods.agent.session.new, { cwd, mcpServers: [] });
    console.log("SESSION", JSON.stringify(session, null, 2));
  } catch (e) {
    console.log("SESSION FAILED", e?.message ?? e, JSON.stringify(e?.data ?? ""));
  }
} catch (e) {
  console.log("INITIALIZE FAILED", e?.message ?? e);
}
clearTimeout(timer);
child.kill();
process.exit(0);
