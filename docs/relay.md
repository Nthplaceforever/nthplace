# The relay: reaching your PC from anywhere

At home the headset talks straight to the brain over Wi-Fi. Away from home it
cannot: the PC sits behind the home router. The relay fixes that without a VPN
and without opening anything on the router.

```
headset  ── wss ──>  relay  <── wss ──  brain (your PC, at home)
          encrypted end to end; the relay cannot read it
```

- The **brain** connects *out* to the relay and waits. Outgoing connections
  pass through any home router.
- The **headset** connects to the relay and names the same room.
- The **relay** (`relay/server.mjs`) passes bytes between them. It stores
  nothing and knows nobody's name.

## What protects it

The headset and PC already share a secret from pairing at home. Everything
comes from that; the secret itself never leaves either device.

- **Room.** 32 hex characters derived from the secret. Without the secret
  nobody can find the room.
- **Handshake.** Each side sends 16 fresh random bytes and proves it knows
  the secret. A brain that cannot prove it is not trusted by the headset, and a
  headset that cannot prove it gets nothing from the brain. Five failures in a
  row and the brain refuses new connections for a while.
- **Frames.** AES-256-CBC, then HMAC-SHA256 over direction, a counter, the IV
  and the ciphertext. The counter must be exactly the next one, so a frame
  cannot be changed, repeated, dropped or reordered unnoticed; any of those
  ends the connection.
- **Inside the brain** a relayed headset is given the same connection a
  program on the PC with the secret gets (`brain/src/relay.ts`), so the approval
  rules and everything else apply unchanged.

The format is in `brain/src/relaycrypto.ts`. The headset's copy must match it
byte for byte.

`node test/relay.test.mjs` (in `brain`) runs a real relay, a real brain and a
stand-in headset on this PC and checks all of the above, including the
refusals.

## Switching it on

Nothing here runs until the brain is given a relay address:

- `--relay wss://relay.example.com` when starting the brain, or
- a file `~/.nthplace/relay.json` containing `{"url": "wss://relay.example.com"}`.

## Running a relay

It is one small Node program with one dependency.

```
cd relay
npm install
PORT=8787 node server.mjs      # listens on 127.0.0.1 only
```

Put a TLS proxy in front so headsets connect with `wss://`. With Caddy, the
whole configuration is:

```
relay.example.com {
    reverse_proxy 127.0.0.1:8787
}
```

Limits built in: 2 MB per message, 4 headsets per room, 30 new connections a
minute per address, 5000 rooms.

## The headset's side

- While connected at home, the brain tells the headset the relay's address
  (`{"type":"relay","url":...}`) and the headset remembers it.
- When the paired PC does not answer directly, the headset tries the relay
  (`BrainClient.RelaySession`, `RelayCrypto.cs`).
- `node tools/relaytest/run.mjs` builds a stand-in headset from the headset's
  own `RelayCrypto.cs` and runs it against a real relay and brain, to prove the
  C# and TypeScript halves agree. It needs the .NET SDK.
- For testing with the real headset, a file in the app's folder overrides the
  address and can force the relay:
  `/sdcard/Android/data/com.nthplace.app/files/relay.json` containing
  `{"url": "ws://<PC address>:8787", "only": true}`. Delete it afterwards.

## The web app

The relay also serves one page, `relay/public/index.html`, at its own address
(`https://relay.example.com/`). It is the same kind of viewer as the headset,
in a browser: a phone, a laptop, anything.

- The page holds no secret. The user types the PC's pairing code into it once;
  the code stays in that browser's storage and is never sent anywhere. The room
  name, the handshake and every frame are made from it in the browser, with the
  same format as the headset (the page's copy must match
  `brain/src/relaycrypto.ts` byte for byte, like `RelayCrypto.cs`).
- What it shows: every agent grouped by what needs the user first, one agent's
  conversation with its steps folded away, requests to allow or deny, the
  lead's package, "while you were out", starting an agent or a team in a
  project, and what an agent changed.
- The brain serves the same page at `http://127.0.0.1:4477/app`, talking to
  the brain directly like the dashboard. There its foot says how to open it on
  a phone: the relay's address and the code.
- It loads nothing from anywhere else, and the relay sends it with a policy
  that lets it talk only to a relay and never be framed. Text from agents is
  put on the page as text only.
- Try it on this PC with scripted agents: `node tools/webtest/stack.mjs`, then
  open the address it prints. `node tools/webtest/shoot.mjs` drives it in a
  headless browser and saves pictures.
- To put a newer page on the relay, copy the `relay` folder over and run
  `setup.sh` again (see its first lines).

## Not done yet

- The pairing code is 8 characters. That is fine between one person's own
  devices and a relay they run; it is too short to stand up to someone who
  records a handshake and guesses offline. Before anyone else uses a relay,
  the code must be longer and the encryption reviewed from outside.
- If the PC sleeps or Nthplace is not running, there is nothing to reach.
- The encryption has not been reviewed by anyone outside. It must be before
  strangers rely on it.
