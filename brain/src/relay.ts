import { existsSync, readFileSync } from "node:fs";
import { join } from "node:path";
import WebSocket from "ws";
import { brainHandshake, roomOf, type Session } from "./relaycrypto.ts";
import { DIR } from "./store.ts";

// The brain's link to the relay, so a paired headset can reach this PC from
// anywhere (docs/relay.md). It is switched on by a relay address: the --relay
// flag, or {"url": "wss://..."} in ~/.nthplace/relay.json. Without one, nothing
// here runs and the brain is reachable only as before.
//
// The brain connects out to the relay and waits. When a headset arrives, the
// two prove to each other that they hold the pairing secret, and from then on
// every message is encrypted between them; the relay passes bytes it cannot
// read. A headset that passes is given a connection to this brain exactly like
// a program on this PC that knows the secret, so nothing else in the brain
// needs to know the relay exists.

const MAX_CHANNELS = 4;
const HANDSHAKE_MS = 10_000;

type Channel = { id: number; hand: ReturnType<typeof brainHandshake>; session: Session | null; local: WebSocket | null; timer: NodeJS.Timeout | null; queue: string[] };

export function relayAddress(flag: string | null): string | null {
  if (flag) return flag;
  const file = join(DIR, "relay.json");
  if (!existsSync(file)) return null;
  try {
    const url = JSON.parse(readFileSync(file, "utf8")).url;
    return typeof url === "string" && /^wss?:\/\//.test(url) ? url : null;
  } catch {
    return null;
  }
}

export function startRelay(url: string, secret: string, port: number): void {
  const base = url.replace(/\/+$/, "");
  const room = roomOf(secret);
  let wait = 1000;
  let failures = 0; // handshakes that did not prove the secret, in a row

  const connect = () => {
    const link = new WebSocket(`${base}/brain/${room}`, { maxPayload: 2 * 1024 * 1024 });
    const channels = new Map<number, Channel>();
    let alive = true;
    const beat = setInterval(() => {
      if (!alive) return link.terminate();
      alive = false;
      try { link.ping(); } catch { /* closing */ }
    }, 25_000);
    link.on("pong", () => { alive = true; });

    const drop = (channel: Channel, tell: boolean) => {
      if (!channels.delete(channel.id)) return;
      if (channel.timer) clearTimeout(channel.timer);
      try { channel.local?.close(); } catch { /* already closed */ }
      if (tell && link.readyState === WebSocket.OPEN) link.send(JSON.stringify({ close: channel.id }));
    };
    const send = (channel: Channel, frame: Buffer) => {
      if (link.readyState !== WebSocket.OPEN) return;
      const head = Buffer.alloc(4);
      head.writeUInt32BE(channel.id);
      link.send(Buffer.concat([head, frame]), { binary: true });
    };

    link.on("open", () => {
      wait = 1000;
      console.log(`  relay: connected to ${base}. A paired headset can reach this PC from anywhere.`);
    });
    link.on("error", () => {});
    link.on("close", () => {
      clearInterval(beat);
      for (const channel of [...channels.values()]) drop(channel, false);
      setTimeout(connect, wait);
      wait = Math.min(wait * 2, 60_000);
    });

    link.on("message", (data, isBinary) => {
      if (!isBinary) {
        let message: { open?: unknown; close?: unknown };
        try { message = JSON.parse(String(data)); } catch { return; }
        if (typeof message.open === "number") {
          const id = message.open;
          // Too many at once, or too many wrong guesses lately: refuse.
          if (channels.size >= MAX_CHANNELS || failures >= 5) return void link.send(JSON.stringify({ close: id }));
          const channel: Channel = { id, hand: brainHandshake(secret), session: null, local: null, timer: null, queue: [] };
          channel.timer = setTimeout(() => drop(channel, true), HANDSHAKE_MS);
          channels.set(id, channel);
        } else if (typeof message.close === "number") {
          const channel = channels.get(message.close);
          if (channel) drop(channel, false);
        }
        return;
      }
      const raw = data as Buffer;
      if (raw.length < 5) return;
      const channel = channels.get(raw.readUInt32BE(0));
      if (!channel) return;
      const frame = raw.subarray(4);

      if (!channel.session) {
        const welcome = channel.hand.welcome(frame);
        if (welcome) return send(channel, welcome);
        const session = channel.hand.confirm(frame);
        if (!session) {
          failures++;
          setTimeout(() => { failures = Math.max(0, failures - 1); }, 10 * 60_000);
          console.log("  relay: refused a connection that did not know this PC's secret");
          return drop(channel, true);
        }
        failures = 0;
        if (channel.timer) clearTimeout(channel.timer);
        channel.timer = null;
        channel.session = session;
        // From here it is a viewer like any other: a connection to this brain.
        const local = new WebSocket(`ws://127.0.0.1:${port}/ws`, { headers: { "X-Nthplace-Token": secret } });
        channel.local = local;
        local.on("open", () => { for (const text of channel.queue.splice(0)) local.send(text); });
        local.on("message", (message) => send(channel, session.seal(String(message))));
        local.on("error", () => {});
        local.on("close", () => drop(channel, true));
        console.log("  relay: the headset connected from outside");
        return;
      }

      const text = channel.session.open(frame);
      if (text === null) {
        console.log("  relay: dropped a connection after a frame that did not check out");
        return drop(channel, true);
      }
      if (channel.local?.readyState === WebSocket.OPEN) channel.local.send(text);
      else channel.queue.push(text);
    });
  };
  connect();
}
