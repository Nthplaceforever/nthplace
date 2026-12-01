// Opens the web app in a headless browser, does a list of steps, and saves
// pictures, so the interface can be checked without a phone in hand.
//
//   node tools/webtest/shoot.mjs <out folder> <width>x<height> <url> [step ...]
//
// Steps:  wait:<ms>   shot:<name>   click:<css selector>   text:<css>=<words>
//         js:<expression>   (its value is printed)
// Console errors from the page are printed as they happen.
import { spawn } from "node:child_process";
import { existsSync, mkdirSync, mkdtempSync, writeFileSync } from "node:fs";
import { createRequire } from "node:module";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const require = createRequire(fileURLToPath(new URL("../../brain/", import.meta.url)));
const WebSocket = require("ws");
const [out, size, url, ...steps] = process.argv.slice(2);
const [width, height] = size.split("x").map(Number);
const browser = ["C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe", "C:/Program Files/Google/Chrome/Application/chrome.exe"].find(existsSync);
if (!browser) { console.error("no Edge or Chrome found"); process.exit(1); }
mkdirSync(out, { recursive: true });
const port = 9300 + Math.floor(Math.random() * 500);
const child = spawn(browser, ["--headless=new", "--disable-gpu", "--no-first-run", "--hide-scrollbars", `--remote-debugging-port=${port}`, `--user-data-dir=${mkdtempSync(join(tmpdir(), "nebula-shot-"))}`, "about:blank"], { stdio: "ignore" });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

let target;
for (let i = 0; i < 40 && !target; i++) {
  await sleep(250);
  try { target = (await (await fetch(`http://127.0.0.1:${port}/json`)).json()).find((t) => t.type === "page"); } catch { /* not up yet */ }
}
if (!target) { child.kill(); console.error("the browser did not start"); process.exit(1); }
const ws = new WebSocket(target.webSocketDebuggerUrl, { perMessageDeflate: false });
await new Promise((r) => ws.on("open", r));
let next = 1;
const waiting = new Map();
ws.on("message", (data) => {
  const m = JSON.parse(String(data));
  if (m.id && waiting.has(m.id)) { waiting.get(m.id)(m); waiting.delete(m.id); }
  if (m.method === "Runtime.exceptionThrown") console.log("PAGE ERROR:", m.params.exceptionDetails.exception?.description || m.params.exceptionDetails.text);
  if (m.method === "Runtime.consoleAPICalled" && m.params.type === "error") console.log("PAGE console.error:", m.params.args.map((a) => a.value ?? a.description).join(" "));
});
const cdp = (method, params = {}) => new Promise((resolve) => { const id = next++; waiting.set(id, resolve); ws.send(JSON.stringify({ id, method, params })); });
const evaluate = async (expression) => (await cdp("Runtime.evaluate", { expression, awaitPromise: true, returnByValue: true })).result?.result?.value;

await cdp("Runtime.enable");
await cdp("Page.enable");
await cdp("Emulation.setDeviceMetricsOverride", { width, height, deviceScaleFactor: 2, mobile: width < 700 });
if (width < 700) await cdp("Emulation.setTouchEmulationEnabled", { enabled: true });
await cdp("Page.navigate", { url });
await sleep(1200);

for (const step of steps) {
  const at = step.indexOf(":"), kind = step.slice(0, at), rest = step.slice(at + 1);
  if (kind === "wait") await sleep(Number(rest));
  else if (kind === "shot") {
    const picture = await cdp("Page.captureScreenshot", { format: "png" });
    writeFileSync(join(out, rest + ".png"), Buffer.from(picture.result.data, "base64"));
    console.log("saved", rest + ".png");
  } else if (kind === "click") {
    const ok = await evaluate(`(() => { const e = document.querySelector(${JSON.stringify(rest)}); if (!e) return false; e.click(); return true; })()`);
    if (!ok) console.log("NOT FOUND:", rest);
    await sleep(350);
  } else if (kind === "text") {
    const eq = rest.indexOf("="), selector = rest.slice(0, eq), words = rest.slice(eq + 1);
    const ok = await evaluate(`(() => { const e = document.querySelector(${JSON.stringify(selector)}); if (!e) return false; e.value = ${JSON.stringify(words)}; e.dispatchEvent(new Event("input", { bubbles: true })); return true; })()`);
    if (!ok) console.log("NOT FOUND:", selector);
  } else if (kind === "js") console.log("js:", JSON.stringify(await evaluate(rest)));
}
ws.close();
child.kill();
process.exit(0);
