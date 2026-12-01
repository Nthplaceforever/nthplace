#!/usr/bin/env node
// Dev helper: call the "MCP for Unity" server directly over HTTP, for when its
// tools are not loaded into the coding agent's session.
//
//   node tools/unity.mjs --list                 list tool names
//   node tools/unity.mjs --schema <tool>        show a tool's arguments
//   node tools/unity.mjs <tool> '<json args>'   call a tool
//
// Needs Unity open with Window > MCP for Unity > server started.
const URL_ = process.env.UNITY_MCP_URL ?? "http://127.0.0.1:8080/mcp";
const headers = { "Content-Type": "application/json", Accept: "application/json, text/event-stream" };
let nextId = 1;

async function rpc(method, params, notify = false) {
  const body = { jsonrpc: "2.0", method, ...(params ? { params } : {}), ...(notify ? {} : { id: nextId++ }) };
  const res = await fetch(URL_, { method: "POST", headers, body: JSON.stringify(body) });
  const sid = res.headers.get("mcp-session-id");
  if (sid) headers["Mcp-Session-Id"] = sid;
  if (notify) return null;
  const text = await res.text();
  // The reply is either plain JSON or an event stream whose last data line holds it.
  const lines = text.split(/\r?\n/).filter((l) => l.startsWith("data:")).map((l) => l.slice(5).trim());
  const msg = JSON.parse(lines.length ? lines[lines.length - 1] : text);
  if (msg.error) throw new Error(`${method}: ${msg.error.message}`);
  return msg.result;
}

const [cmd, arg] = process.argv.slice(2);
if (!cmd) { console.error("usage: unity.mjs --list | --schema <tool> | <tool> '<json>'"); process.exit(1); }
try {
  await rpc("initialize", { protocolVersion: "2025-06-18", capabilities: {}, clientInfo: { name: "nthplace-dev", version: "0" } });
  await rpc("notifications/initialized", undefined, true);
  if (cmd === "--list" || cmd === "--schema") {
    const { tools } = await rpc("tools/list");
    if (cmd === "--list") console.log(tools.map((t) => t.name).join("\n"));
    else {
      const t = tools.find((x) => x.name === arg);
      console.log(t ? JSON.stringify({ description: t.description, input: t.inputSchema }, null, 1) : `no tool named ${arg}`);
    }
  } else {
    const result = await rpc("tools/call", { name: cmd, arguments: arg ? JSON.parse(arg) : {} });
    for (const c of result.content ?? []) console.log(c.type === "text" ? c.text : `[${c.type} content]`);
    if (result.isError) process.exit(2);
  }
} catch (e) {
  console.error(e.message.includes("fetch failed") ? "Cannot reach Unity's MCP server. Is Unity open with the server started?" : e.message);
  process.exit(1);
}
