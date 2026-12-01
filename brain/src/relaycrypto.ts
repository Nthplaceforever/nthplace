import { createCipheriv, createDecipheriv, createHmac, randomBytes, timingSafeEqual } from "node:crypto";

// End-to-end encryption between a headset and the brain when they talk through
// the relay (see docs/relay.md). The relay only ever sees what this produces.
//
// Both ends already share the secret from pairing. Everything is derived from
// it; the secret itself never leaves either device:
//
//   room       names the pair at the relay
//   handshake  each end sends 16 fresh random bytes and proves it knows the
//              secret; the session's keys come from both, so an old recorded
//              session cannot be replayed
//   frames     AES-256-CBC, then HMAC-SHA256 over direction, counter, IV and
//              ciphertext. The counter must be exactly the next one, so a frame
//              cannot be dropped, repeated or reordered unnoticed.
//
// AES-CBC with HMAC (rather than AES-GCM) because it is available on every
// platform the headset app is built for. Keep this file and
// body/Assets/Scripts/RelayCrypto.cs in step: they must agree byte for byte.

const hmac = (key: Buffer | string, ...parts: (Buffer | string)[]): Buffer => {
  const h = createHmac("sha256", key);
  for (const part of parts) h.update(part);
  return h.digest();
};

export const HELLO = 0x01; // viewer -> brain: nonceV
export const WELCOME = 0x02; // brain -> viewer: nonceB, proof
export const CONFIRM = 0x03; // viewer -> brain: proof
export const DATA = 0x10;

// The three labels below ("orrery relay room v1", "... enc v1", "... mac v1")
// are part of the wire format, not names: they are mixed into the keys, so a
// headset app, a phone page and a brain agree only if all three use the same
// words. They keep the project's first name on purpose. Changing them cuts off
// every app and page already installed, as the rename to Nthplace did for an
// hour; if they ever must change, call it v2 and have the brain accept both.
export function roomOf(secret: string): string {
  return hmac(secret, "orrery relay room v1").subarray(0, 16).toString("hex");
}

export type Session = { seal: (text: string) => Buffer; open: (frame: Buffer) => string | null };

function session(secret: string, nonceV: Buffer, nonceB: Buffer, iAm: "V" | "B"): Session {
  const encKey = hmac(hmac(secret, "orrery relay enc v1"), nonceV, nonceB);
  const macKey = hmac(hmac(secret, "orrery relay mac v1"), "s", nonceV, nonceB);
  const peer = iAm === "V" ? "B" : "V";
  let sent = 0n;
  let received = 0n;
  const counter = (n: bigint) => {
    const b = Buffer.alloc(8);
    b.writeBigUInt64BE(n);
    return b;
  };
  return {
    seal(text) {
      const iv = randomBytes(16);
      const cipher = createCipheriv("aes-256-cbc", encKey, iv);
      const body = Buffer.concat([cipher.update(text, "utf8"), cipher.final()]);
      const count = counter(sent++);
      const tag = hmac(macKey, iAm, count, iv, body);
      return Buffer.concat([Buffer.from([DATA]), count, iv, body, tag]);
    },
    open(frame) {
      if (frame.length < 1 + 8 + 16 + 16 + 32 || frame[0] !== DATA) return null;
      const count = frame.subarray(1, 9);
      const iv = frame.subarray(9, 25);
      const body = frame.subarray(25, frame.length - 32);
      const tag = frame.subarray(frame.length - 32);
      if (!count.equals(counter(received))) return null; // not the next frame
      if (!timingSafeEqual(tag, hmac(macKey, peer, count, iv, body))) return null;
      received++;
      try {
        const decipher = createDecipheriv("aes-256-cbc", encKey, iv);
        return Buffer.concat([decipher.update(body), decipher.final()]).toString("utf8");
      } catch {
        return null;
      }
    },
  };
}

const proof = (secret: string, who: "b" | "v", nonceV: Buffer, nonceB: Buffer) => hmac(hmac(secret, "orrery relay mac v1"), who, nonceV, nonceB);

// --- the brain's side of the handshake -------------------------------------------

export function brainHandshake(secret: string) {
  let nonceV: Buffer | null = null;
  const nonceB = randomBytes(16);
  return {
    // Answers the viewer's hello, or null if it is not one.
    welcome(hello: Buffer): Buffer | null {
      if (hello.length !== 17 || hello[0] !== HELLO) return null;
      nonceV = Buffer.from(hello.subarray(1));
      return Buffer.concat([Buffer.from([WELCOME]), nonceB, proof(secret, "b", nonceV, nonceB)]);
    },
    // Checks the viewer's proof. A session if it knows the secret, else null.
    confirm(frame: Buffer): Session | null {
      if (!nonceV || frame.length !== 33 || frame[0] !== CONFIRM) return null;
      if (!timingSafeEqual(frame.subarray(1), proof(secret, "v", nonceV, nonceB))) return null;
      return session(secret, nonceV, nonceB, "B");
    },
  };
}

// --- the viewer's side (used by tests; the headset has its own copy in C#) --------

export function viewerHandshake(secret: string) {
  const nonceV = randomBytes(16);
  return {
    hello: Buffer.concat([Buffer.from([HELLO]), nonceV]),
    // Checks the brain's proof and answers with the viewer's own.
    finish(welcome: Buffer): { confirm: Buffer; session: Session } | null {
      if (welcome.length !== 49 || welcome[0] !== WELCOME) return null;
      const nonceB = Buffer.from(welcome.subarray(1, 17));
      if (!timingSafeEqual(welcome.subarray(17), proof(secret, "b", nonceV, nonceB))) return null;
      return { confirm: Buffer.concat([Buffer.from([CONFIRM]), proof(secret, "v", nonceV, nonceB)]), session: session(secret, nonceV, nonceB, "V") };
    },
  };
}
