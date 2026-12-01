#!/usr/bin/env node
// Builds the headset app and puts it on the Quest. One command, safe to run by
// a person or an agent:
//
//   node tools/push.mjs                build, install, restart the app
//   node tools/push.mjs --install      install the last build without rebuilding
//   node tools/push.mjs --rollback     put back the build from before the last one
//   node tools/push.mjs --good         mark the build on the headset as known good;
//                                      --rollback then returns to it
//   node tools/push.mjs --wifi         set up installing over Wi-Fi (headset on USB once)
//   node tools/push.mjs --status       show what is connected and what would be built
//
// It refuses to build while the Unity editor is open or while another push is
// running, because either one corrupts the build. It warns about uncommitted
// changes, since whatever is in the folder is what ends up on the headset.

import { spawnSync } from "node:child_process";
import { copyFileSync, existsSync, mkdirSync, readFileSync, rmSync, statSync, writeFileSync, readdirSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");
const body = join(root, "body");
const apk = join(body, "Builds", "Nthplace.apk");
const previousApk = join(body, "Builds", "Nthplace.previous.apk");
const goodApk = join(body, "Builds", "Nthplace.good.apk");
const log = join(body, "Logs", "quest-build.log");
const lock = join(tmpdir(), "nthplace-push.lock");
const APP = "com.nthplace.app";
const ACTIVITY = `${APP}/com.unity3d.player.UnityPlayerGameActivity`;

const args = new Set(process.argv.slice(2));
const say = (text) => console.log(text);
const fail = (text) => { console.error("\nSTOPPED: " + text); process.exit(1); };
const run = (command, commandArgs, options = {}) => spawnSync(command, commandArgs, { encoding: "utf8", ...options });

// --- find Unity and adb ------------------------------------------------------

function unityEditor() {
  const version = readFileSync(join(body, "ProjectSettings", "ProjectVersion.txt"), "utf8").match(/m_EditorVersion:\s*(\S+)/)?.[1];
  const hub = "C:/Program Files/Unity/Hub/Editor";
  const exe = join(hub, version ?? "", "Editor", "Unity.exe");
  if (version && existsSync(exe)) return exe;
  for (const dir of existsSync(hub) ? readdirSync(hub) : []) {
    const other = join(hub, dir, "Editor", "Unity.exe");
    if (existsSync(other)) return other;
  }
  fail(`Unity ${version ?? ""} was not found under ${hub}.`);
}

function adbPath(unity) {
  const bundled = join(dirname(unity), "Data", "PlaybackEngines", "AndroidPlayer", "SDK", "platform-tools", "adb.exe");
  if (existsSync(bundled)) return bundled;
  fail("adb was not found. Install Android Build Support for this Unity version.");
}

const unity = unityEditor();
const adb = adbPath(unity);

const wifiNote = join(tmpdir(), "nthplace-headset-address.txt");

function listDevices() {
  const out = run(adb, ["devices"], { timeout: 20000 }).stdout ?? "";
  return out.split(/\r?\n/).slice(1).map((line) => line.trim().split(/\s+/)).filter((p) => p.length === 2 && p[1] === "device").map((p) => p[0]);
}

function devices() {
  let found = listDevices();
  // The Wi-Fi link drops when the headset sleeps. Try the address that worked last time.
  if (!found.length && existsSync(wifiNote)) {
    run(adb, ["connect", readFileSync(wifiNote, "utf8").trim()], { timeout: 20000 });
    found = listDevices();
  }
  return found;
}

function unityIsOpen() {
  const out = run("tasklist", ["/FI", "IMAGENAME eq Unity.exe", "/FO", "CSV", "/NH"]).stdout ?? "";
  return out.includes("Unity.exe");
}

function uncommitted() {
  const out = run("git", ["-C", root, "status", "--short", "--", "body/Assets", "body/Packages", "body/ProjectSettings"]).stdout ?? "";
  return out.split(/\r?\n/).filter(Boolean);
}

// --- actions -----------------------------------------------------------------

function status() {
  const found = devices();
  say(`Headsets connected: ${found.length ? found.join(", ") : "none (plug in the USB cable, or run --wifi once)"}`);
  say(`Unity editor: ${unityIsOpen() ? "OPEN (close it before building)" : "closed"}`);
  say(`Last build: ${existsSync(apk) ? new Date(statSync(apk).mtimeMs).toLocaleString() : "none yet"}`);
  const changes = uncommitted();
  say(changes.length ? `Uncommitted headset changes (these would be in the build):\n  ${changes.join("\n  ")}` : "No uncommitted headset changes.");
}

function wifi() {
  const usb = devices().find((d) => !d.includes(":"));
  if (!usb) fail("Plug the headset in with USB first; Wi-Fi installs are switched on over the cable.");
  const address = (run(adb, ["-s", usb, "shell", "ip", "-4", "addr", "show", "wlan0"]).stdout ?? "").match(/inet (\d+\.\d+\.\d+\.\d+)/)?.[1];
  if (!address) fail("The headset is not on Wi-Fi.");
  run(adb, ["-s", usb, "tcpip", "5555"], { timeout: 20000 });
  // Give the headset a moment to restart its debugging service.
  spawnSync(process.execPath, ["-e", "setTimeout(()=>{},2500)"]);
  const out = run(adb, ["connect", `${address}:5555`], { timeout: 20000 }).stdout ?? "";
  say(out.trim());
  if (!/connected/.test(out)) fail("Could not connect over Wi-Fi.");
  writeFileSync(wifiNote, `${address}:5555`);
  say(`Wi-Fi installs are on (${address}). You can unplug the cable.`);
  say("This lasts until the headset restarts; after a restart, plug in once and run --wifi again.");
}

function build() {
  if (unityIsOpen()) fail("The Unity editor is open. Close it (File > Exit), then run this again.");
  const changes = uncommitted();
  if (changes.length) say(`Note: uncommitted headset changes will be in this build:\n  ${changes.join("\n  ")}\n`);
  mkdirSync(dirname(log), { recursive: true });
  // Keep the build being replaced, so there is something to go back to.
  if (existsSync(apk)) copyFileSync(apk, previousApk);
  say("Building the headset app (2 to 4 minutes)...");
  const started = Date.now();
  const result = run(unity, ["-batchmode", "-quit", "-projectPath", body, "-buildTarget", "Android", "-executeMethod", "Nthplace.EditorTools.NthplaceSetup.BuildQuest", "-logFile", log], { stdio: "ignore" });
  const text = existsSync(log) ? readFileSync(log, "utf8") : "";
  const errors = [...new Set(text.split(/\r?\n/).filter((line) => /error CS\d+/.test(line)))];
  if (errors.length) fail(`The code does not compile:\n  ${errors.slice(0, 12).join("\n  ")}`);
  const summary = text.match(/\[Nthplace\] Quest build (\w+)[^\r\n]*/);
  if (result.status !== 0 || !summary || summary[1] !== "Succeeded" || !existsSync(apk) || statSync(apk).mtimeMs < started) {
    fail(`The build did not succeed. See ${log}`);
  }
  say(`Built in ${Math.round((Date.now() - started) / 1000)} s.`);
}

function install(file = apk) {
  if (!existsSync(file)) fail("There is no build yet. Run without --install first.");
  // The same headset can show up twice, once by cable and once by Wi-Fi.
  const seen = new Set();
  const found = devices().filter((device) => {
    const serial = (run(adb, ["-s", device, "shell", "getprop", "ro.serialno"], { timeout: 20000 }).stdout ?? "").trim() || device;
    if (seen.has(serial)) return false;
    seen.add(serial);
    return true;
  });
  if (!found.length) fail("No headset is connected. Wake the headset (put it on) and run:  node tools/push.mjs --install\nIf that still fails, plug in the USB cable and run:  node tools/push.mjs --wifi");
  for (const device of found) {
    say(`Installing on ${device}...`);
    const out = run(adb, ["-s", device, "install", "-r", file], { timeout: 180000 });
    if (!/Success/.test(out.stdout ?? "")) fail(`Install failed on ${device}: ${(out.stdout ?? "").trim()} ${(out.stderr ?? "").trim()}`);
    run(adb, ["-s", device, "shell", "am", "force-stop", APP], { timeout: 20000 });
    run(adb, ["-s", device, "shell", "am", "start", "-n", ACTIVITY], { timeout: 20000 });
  }
  say("Installed and restarted. Put the headset on.");
}

// --- one push at a time ------------------------------------------------------

function pidAlive(pid) {
  try { process.kill(pid, 0); return true; } catch { return false; }
}

function withLock(action) {
  if (existsSync(lock)) {
    const note = readFileSync(lock, "utf8").trim();
    const owner = Number(note.match(/pid (\d+)/)?.[1]);
    const age = Date.now() - statSync(lock).mtimeMs;
    // A lock whose owner is gone was left by a push that crashed.
    if (age < 20 * 60 * 1000 && owner && pidAlive(owner)) fail(`Another push is running (${note}). Wait for it to finish.`);
  }
  writeFileSync(lock, `started ${new Date().toLocaleTimeString()} by pid ${process.pid}`);
  // "fail" exits the process, which skips "finally", so release the lock on exit.
  process.on("exit", () => rmSync(lock, { force: true }));
  action();
}

if (args.has("--status")) status();
else if (args.has("--wifi")) wifi();
else if (args.has("--install")) withLock(() => install());
else if (args.has("--good")) {
  if (!existsSync(apk)) fail("There is no build to mark.");
  copyFileSync(apk, goodApk);
  say("Marked the current build as known good. --rollback returns to it.");
} else if (args.has("--rollback")) {
  const target = existsSync(goodApk) ? goodApk : previousApk;
  if (!existsSync(target)) fail("There is no earlier build kept to go back to.");
  say(`Going back to ${target === goodApk ? "the build marked good" : "the build from before the last one"}...`);
  withLock(() => install(target));
}
else withLock(() => { build(); install(); });
