// The Nthplace relay: lets a headset reach its own PC from anywhere.
//
// The brain on the PC makes an outgoing connection here and waits. A headset
// connects here too, naming the same room. The relay passes bytes between
// them and nothing else. It cannot read them (they are encrypted end to end
// with a secret only the headset and PC hold), it stores nothing, and it
// knows nobody's name: a room is 32 hex characters derived from that secret.
//
//   node server.mjs            listens on PORT (default 8787), plain HTTP.
//                              Put a TLS proxy such as Caddy in front of it.
//
//   brain  -> wss://host/brain/<room>    one per room; a newer one replaces it
//   viewer -> wss://host/viewer/<room>   refused if the brain is not there
//   GET /                                the web app (public/index.html): the same
//                                        viewer as the headset, in a browser. The
//                                        page holds no secret; the code is typed
//                                        into it and never leaves that browser.
//   GET /health                          "nthplace relay"
//
// To the brain, each viewer is a numbered channel: {"open":n} and {"close":n}
// as text, and its data as binary frames that start with the 4-byte number.
// To the viewer, the relay is a plain pipe of binary frames.
import { createServer } from "node:http";
import { readFileSync } from "node:fs";
import { WebSocketServer } from "ws";

const PORT = Number(process.env.PORT || 8787);
const MAX_FRAME = 2 * 1024 * 1024; // a spoken sentence is the largest thing sent
const MAX_VIEWERS = 4; // per room
const MAX_ROOMS = 5000;
const PER_MINUTE = 30; // new connections per address
const ROOM = /^\/(brain|viewer)\/([0-9a-f]{32})$/;

const rooms = new Map(); // room -> { brain, viewers: Map<number, ws>, next }
const recent = new Map(); // address -> [timestamps]

function tooMany(address) {
  const now = Date.now();
  const times = (recent.get(address) || []).filter((t) => now - t < 60_000);
  times.push(now);
  recent.set(address, times);
  return times.length > PER_MINUTE;
}
setInterval(() => {
  const now = Date.now();
  for (const [address, times] of recent) if (!times.some((t) => now - t < 60_000)) recent.delete(address);
}, 60_000).unref();

// The web app is one file with nothing loaded from elsewhere. It may only talk
// to a relay, cannot be framed by another site, and sends no referrer.
let page = null;
try { page = readFileSync(new URL("./public/index.html", import.meta.url)); } catch { /* run without the web app */ }
const PAGE_HEADERS = {
  "content-type": "text/html; charset=utf-8",
  "cache-control": "no-cache",
  "content-security-policy": "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; img-src data:; connect-src 'self' ws: wss:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
  "x-content-type-options": "nosniff",
  "x-frame-options": "DENY",
  "referrer-policy": "no-referrer",
};

const http = createServer((req, res) => {
  // Nothing to see about anyone: no room list, no counts by room.
  const path = (req.url || "").split("?")[0];
  if (req.method === "GET" && page && (path === "/" || path === "/index.html")) {
    res.writeHead(200, PAGE_HEADERS);
    res.end(page);
    return;
  }
  const health = path === "/health" || (path === "/" && !page);
  res.writeHead(health ? 200 : 404, { "content-type": "text/plain" });
  res.end(health ? "nthplace relay\n" : "not found\n");
});
const wss = new WebSocketServer({ noServer: true, maxPayload: MAX_FRAME });

http.on("upgrade", (req, socket, head) => {
  socket.on("error", () => {});
  const refuse = (status) => socket.end(`HTTP/1.1 ${status}\r\n\r\n`);
  const match = ROOM.exec((req.url || "").split("?")[0]);
  if (!match) return refuse("404 Not Found");
  const forwarded = req.headers["x-forwarded-for"];
  const address = (typeof forwarded === "string" ? forwarded.split(",")[0].trim() : "") || req.socket.remoteAddress || "?";
  if (tooMany(address)) return refuse("429 Too Many Requests");
  const [, role, name] = match;
  let room = rooms.get(name);
  if (role === "viewer" && (!room || !room.brain)) return refuse("404 Not Found"); // that PC is not connected
  if (role === "viewer" && room.viewers.size >= MAX_VIEWERS) return refuse("429 Too Many Requests");
  if (role === "brain" && !room && rooms.size >= MAX_ROOMS) return refuse("503 Service Unavailable");
  wss.handleUpgrade(req, socket, head, (ws) => {
    ws.on("error", () => {});
    if (role === "brain") brain(ws, name);
    else viewer(ws, name);
  });
});

function brain(ws, name) {
  let room = rooms.get(name);
  if (!room) rooms.set(name, (room = { brain: null, viewers: new Map(), next: 1 }));
  // The PC reconnected (it restarted, or its network changed): the old link and its viewers go.
  if (room.brain) {
    try { room.brain.close(4000, "replaced"); } catch {}
    for (const v of room.viewers.values()) try { v.close(4001, "the PC reconnected"); } catch {}
    room.viewers.clear();
  }
  room.brain = ws;
  ws.on("message", (data, isBinary) => {
    if (isBinary) {
      if (data.length < 4) return;
      const target = room.viewers.get(data.readUInt32BE(0));
      if (target && target.readyState === 1) target.send(data.subarray(4), { binary: true });
      return;
    }
    let message;
    try { message = JSON.parse(String(data)); } catch { return; }
    if (message && Number.isInteger(message.close)) {
      const target = room.viewers.get(message.close);
      if (target) try { target.close(4002, "closed by the PC"); } catch {}
    }
  });
  ws.on("close", () => {
    if (room.brain !== ws) return;
    room.brain = null;
    for (const v of room.viewers.values()) try { v.close(4003, "the PC went away"); } catch {}
    room.viewers.clear();
    rooms.delete(name);
  });
}

function viewer(ws, name) {
  const room = rooms.get(name);
  if (!room || !room.brain || room.brain.readyState !== 1) return ws.close(4004, "that PC is not connected");
  const id = room.next++;
  room.viewers.set(id, ws);
  room.brain.send(JSON.stringify({ open: id }));
  const head = Buffer.alloc(4);
  head.writeUInt32BE(id);
  ws.on("message", (data, isBinary) => {
    if (!isBinary) return; // viewers only ever send sealed frames
    if (room.brain && room.brain.readyState === 1) room.brain.send(Buffer.concat([head, data]), { binary: true });
  });
  ws.on("close", () => {
    if (room.viewers.get(id) !== ws) return;
    room.viewers.delete(id);
    if (room.brain && room.brain.readyState === 1) room.brain.send(JSON.stringify({ close: id }));
  });
}

// Keep links alive through home routers and proxies, and drop dead ones.
setInterval(() => {
  for (const ws of wss.clients) {
    if (ws.alive === false) { ws.terminate(); continue; }
    ws.alive = false;
    try { ws.ping(); } catch {}
  }
}, 25_000).unref();
wss.on("connection", (ws) => { ws.alive = true; ws.on("pong", () => { ws.alive = true; }); });

http.listen(PORT, process.env.HOST || "127.0.0.1", () => console.log(`nthplace relay on ${process.env.HOST || "127.0.0.1"}:${PORT}`));
