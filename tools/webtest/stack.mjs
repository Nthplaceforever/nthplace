// Runs everything the web app needs on this PC, with scripted agents: no
// tokens, nothing touched, nothing sent outside.
//
//   node tools/webtest/stack.mjs
//
//   relay        http://127.0.0.1:8790/          (serves the web app, as the real one does)
//   stand-in     brain/test/fakebrain.mjs on 4493, joined to the relay with the
//                brain's real relay code (brain/src/relay.ts)
//   open         http://127.0.0.1:8790/#k=TESTCODE
//   drive        curl "http://127.0.0.1:4493/do?cmd=away"   (see fakebrain.mjs)
import { spawn } from "node:child_process";
import { fileURLToPath } from "node:url";
import { startRelay } from "../../brain/src/relay.ts";

const root = fileURLToPath(new URL("../..", import.meta.url));
const RELAY = Number(process.env.RELAY_PORT || 8790);
const BRAIN = Number(process.env.BRAIN_PORT || 4493);
export const CODE = "TESTCODE";

// Two of these fight over the same room at the relay and keep cutting each other off.
try {
  await fetch(`http://127.0.0.1:${RELAY}/health`);
  console.error(`something already answers on port ${RELAY}: stop it first`);
  process.exit(1);
} catch { /* free: good */ }

const children = [
  spawn(process.execPath, ["server.mjs"], { cwd: root + "relay", env: { ...process.env, PORT: String(RELAY) }, stdio: "inherit" }),
  spawn(process.execPath, ["test/fakebrain.mjs", "--port", String(BRAIN), "--agents", "3"], { cwd: root + "brain", stdio: "ignore" }),
];
const stop = () => { for (const child of children) child.kill(); process.exit(0); };
process.on("SIGINT", stop);
process.on("SIGTERM", stop);

setTimeout(() => {
  startRelay(`ws://127.0.0.1:${RELAY}`, CODE, BRAIN);
  console.log(`web app:  http://127.0.0.1:${RELAY}/#k=${CODE}`);
}, 1200);
