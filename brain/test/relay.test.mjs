// End-to-end check of the relay: a real relay, a real brain (temporary, no
// agents), and a stand-in headset, all on this PC.
//
//   node test/relay.test.mjs
//
// It checks that a headset holding the secret gets through and can talk to the
// brain, and that everything else is refused: a wrong secret, a tampered frame,
// a replayed frame, and a room whose PC is not connected.
import { spawn } from "node:child_process";
import { mkdtempSync, readFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import WebSocket from "ws";
import { roomOf, viewerHandshake } from "../src/relaycrypto.ts";

const here = dirname(fileURLToPath(import.meta.url));
const RELAY = 8791, BRAIN = 4489;
const home = mkdtempSync(join(tmpdir(), "nthplace-relay-test-"));
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const children = [];
const start = (cwd, args, env) => { const c = spawn(process.execPath, args, { cwd, env: { ...process.env, ...env }, stdio: ["ignore", "pipe", "pipe"] }); c.out = ""; c.stdout.on("data", (d) => (c.out += d)); c.stderr.on("data", (d) => (c.out += d)); children.push(c); return c; };
const stop = () => { for (const c of children) try { c.kill(); } catch {} };
let failed = 0;
const check = (name, ok, detail = "") => { console.log(`${ok ? "ok  " : "FAIL"} ${name}${detail ? "  (" + detail + ")" : ""}`); if (!ok) failed++; };

const relay = start(join(here, "..", "..", "relay"), ["server.mjs"], { PORT: String(RELAY) });
const brain = start(join(here, ".."), ["src/index.ts", "--quiet", "--no-guide", "--port", String(BRAIN), "--relay", `ws://127.0.0.1:${RELAY}`], { NTHPLACE_HOME: home });
for (let i = 0; i < 40 && !brain.out.includes("relay: connected"); i++) await sleep(250);
check("the brain connects out to the relay", brain.out.includes("relay: connected"), brain.out.includes("relay: connected") ? "" : (brain.out + relay.out).slice(-300));
const secret = JSON.parse(readFileSync(join(home, "config.json"), "utf8")).token;

// A stand-in headset: connects to the relay, shakes hands, then reads and writes sealed frames.
function headset(withSecret, room = roomOf(secret)) {
  return new Promise((resolve) => {
    const ws = new WebSocket(`ws://127.0.0.1:${RELAY}/viewer/${room}`);
    const hand = viewerHandshake(withSecret);
    const state = { ws, session: null, messages: [], closed: false, refused: false, raw: [] };
    const done = setTimeout(() => resolve(state), 4000);
    ws.on("unexpected-response", (_q, res) => { state.refused = res.statusCode; clearTimeout(done); resolve(state); });
    ws.on("error", () => {});
    ws.on("open", () => ws.send(hand.hello));
    ws.on("close", () => { state.closed = true; clearTimeout(done); resolve(state); });
    ws.on("message", (data) => {
      if (!state.session) {
        const result = hand.finish(data);
        if (!result) { state.badBrain = true; ws.close(); return; }
        state.session = result.session;
        ws.send(result.confirm);
        return;
      }
      state.raw.push(data);
      const text = state.session.open(data);
      if (text !== null) state.messages.push(JSON.parse(text));
      if (state.messages.some((m) => m.type === "snapshot")) { clearTimeout(done); resolve(state); }
    });
  });
}

// 1. The right secret gets through and sees the brain.
const good = await headset(secret);
check("a headset with the secret receives the brain's snapshot", good.messages.some((m) => m.type === "snapshot"));

// 2. It can ask the brain something and get the answer back.
good.ws.send(good.session.seal(JSON.stringify({ type: "report", kind: "board" })));
for (let i = 0; i < 20 && !good.messages.some((m) => m.type === "report"); i++) await sleep(150);
check("a request through the relay is answered", good.messages.some((m) => m.type === "report"));

// 3. The relay never sees readable text.
check("frames on the wire are not readable", good.raw.length > 0 && !good.raw.some((f) => f.toString("latin1").includes("snapshot")));

// 4. A replayed frame ends the connection.
const frame = good.session.seal(JSON.stringify({ type: "report", kind: "board" }));
good.ws.send(frame);
good.ws.send(frame);
for (let i = 0; i < 20 && !good.closed; i++) await sleep(150);
check("a repeated frame is refused and the connection dropped", good.closed);

// 5. A tampered frame ends the connection.
const second = await headset(secret);
const sealed = second.session.seal(JSON.stringify({ type: "report", kind: "board" }));
sealed[30] ^= 1;
second.ws.send(sealed);
for (let i = 0; i < 20 && !second.closed; i++) await sleep(150);
check("a tampered frame is refused and the connection dropped", second.closed);

// 6. The wrong secret (but the right room) gets nothing.
const wrong = await headset("not-the-secret");
check("a wrong secret gets no session and no data", wrong.messages.length === 0 && (wrong.badBrain === true || wrong.closed));

// 7. A room with no PC behind it is refused by the relay.
const nobody = await headset(secret, "0".repeat(32));
check("a room with no PC connected is refused", nobody.refused === 404);

// 8. The relay gives nothing away over plain HTTP.
const page = await (await fetch(`http://127.0.0.1:${RELAY}/health`)).text();
check("the relay's page lists nothing", page.trim() === "nthplace relay");

stop();
console.log(failed ? `${failed} check(s) failed` : "all relay checks passed");
process.exit(failed ? 1 : 0);
