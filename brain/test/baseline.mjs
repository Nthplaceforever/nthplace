// Not part of `npm test`: a measurement. Run with  node test/baseline.mjs
//
// What a new agent's conversation starts with, by part, under different session
// options. It starts the agent program, opens a session in an empty folder with
// each set of options, and sends "/context", which is answered without a model
// call. No tokens are spent.

import { spawn } from "node:child_process";
import { mkdtempSync } from "node:fs";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { Readable, Writable } from "node:stream";
import { client, methods, ndJsonStream, PROTOCOL_VERSION } from "@agentclientprotocol/sdk";

const require = createRequire(import.meta.url);
const adapter = join(dirname(require.resolve("@agentclientprotocol/claude-agent-acp/package.json")), "dist", "index.js");
const ask = { permissions: { ask: ["Bash", "Edit", "Write"] } };

// What an agent needs to read, change, search and run code, and to keep a list of what it is doing.
const CODE_TOOLS = ["Bash", "Read", "Edit", "Write", "Glob", "Grep", "TodoWrite"];

const VARIANTS = {
  "as before (everything the user has)": { extraArgs: { settings: JSON.stringify(ask) } },
  "no personal settings": { settingSources: ["project", "local"], settings: ask },
  "and no connectors": { settingSources: ["project", "local"], strictMcpConfig: true, settings: { ...ask, disableClaudeAiConnectors: true } },
  "and no skills (blank)": { settingSources: ["project", "local"], strictMcpConfig: true, skills: [], settings: { ...ask, disableClaudeAiConnectors: true } },
  "blank, tools found on demand": { settingSources: ["project", "local"], strictMcpConfig: true, skills: [], settings: { ...ask, disableClaudeAiConnectors: true, env: { ENABLE_TOOL_SEARCH: "true" } }, env: { ENABLE_TOOL_SEARCH: "true" } },
  "blank, only the tools for code": { settingSources: ["project", "local"], strictMcpConfig: true, skills: [], tools: CODE_TOOLS, settings: { ...ask, disableClaudeAiConnectors: true } },
  "blank, tools for code, no git notes": { settingSources: ["project", "local"], strictMcpConfig: true, skills: [], tools: CODE_TOOLS, settings: { ...ask, disableClaudeAiConnectors: true, includeGitInstructions: false, autoMemoryEnabled: false } },
};

async function context(options) {
  const cwd = mkdtempSync(join(tmpdir(), "nebula-baseline-"));
  const child = spawn(process.execPath, [adapter], { cwd, stdio: ["pipe", "pipe", "ignore"] });
  try {
    const stream = ndJsonStream(Writable.toWeb(child.stdin), Readable.toWeb(child.stdout));
    const conn = client({ name: "nthplace-baseline" }).onRequest(methods.client.session.requestPermission, async () => ({ outcome: { outcome: "cancelled" } })).connect(stream);
    await conn.agent.request(methods.agent.initialize, { protocolVersion: PROTOCOL_VERSION, clientCapabilities: {}, clientInfo: { name: "nthplace-baseline", version: "0.0.0" } });
    const session = await conn.agent.buildSession({ cwd, mcpServers: [], _meta: { claudeCode: { options } } }).start();
    let text = "";
    void session.prompt("/context").catch(() => {});
    for (;;) {
      const msg = await session.nextUpdate();
      if (msg.kind === "stop") break;
      if (msg.update.sessionUpdate === "agent_message_chunk" && msg.update.content.type === "text") text += msg.update.content.text;
    }
    return text;
  } finally {
    child.kill();
  }
}

for (const [name, options] of Object.entries(VARIANTS)) {
  try {
    const text = await context(options);
    const total = /\*\*Tokens:\*\*\s*([^\n]+)/.exec(text)?.[1]?.trim() ?? "?";
    const rows = [...text.matchAll(/^\| ([A-Za-z][A-Za-z ()]+?) \| ([\d.]+k?) \|/gm)].filter((m) => !/Free space|Autocompact|Category/.test(m[1])).map((m) => `${m[1]} ${m[2]}`).filter((row, i, all) => all.indexOf(row) === i);
    console.log(`${name}: ${total}\n    ${rows.join(", ")}`);
  } catch (e) {
    console.log(`${name}: FAILED ${e instanceof Error ? e.message : e}`);
  }
}
process.exit(0);
