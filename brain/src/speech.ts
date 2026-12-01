import { spawn } from "node:child_process";
import { existsSync, readFileSync } from "node:fs";
import { homedir } from "node:os";
import { join } from "node:path";
import type { BrainMessage } from "./protocol.ts";

// Agents speak. At the moments worth hearing without looking (an agent needs
// approval, finishes, or fails), the brain makes a short piece of audio and
// sends it to every viewer, which plays it from where that agent is.
//
// The audio is one of two things:
//
//   - Your own sound file, if there is one for that agent and moment:
//       ~/.orrery/sounds/<agent>/<moment>.wav     for one agent
//       ~/.orrery/sounds/<moment>.wav             for every agent
//     where <moment> is needs_approval, done or error. Plain WAV, 16-bit.
//
//   - Otherwise a spoken sentence, using the voices built into Windows. Each
//     agent keeps the same voice and pitch, so they can be told apart by ear.
//
// Either way viewers receive raw 16-bit samples, so they need no file decoder.

const SOUNDS = join(process.env.ORRERY_HOME || join(homedir(), ".orrery"), "sounds");
const RATE = 16000;
const MIN_GAP_MS = 2500; // per agent, so a burst of requests is not a burst of talking
const PITCHES = ["+0%", "+18%", "-14%"];

type Moment = "needs_approval" | "done" | "error" | "package";
type Audio = { rate: number; channels: number; pcm: Buffer };

let voices: string[] = [];
const lastState = new Map<string, string>();
const lastSpoke = new Map<string, number>();
// A waiting package is sent again after every snapshot; it is announced once.
const announced = new Set<string>();
// One at a time, in order, so two agents finishing together do not garble.
let queue: Promise<void> = Promise.resolve();

export function startSpeech(send: (msg: BrainMessage) => void, taps: ((msg: BrainMessage) => void)[]): void {
  if (process.platform === "win32") {
    void runPowerShell(LIST_VOICES, {})
      .then((out) => {
        voices = out.toString("utf8").split(/\r?\n/).map((v) => v.trim()).filter(Boolean);
        if (voices.length) console.log(`  speech: on (${voices.length} voices)`);
        else console.log("  speech: no Windows voices found; only your own sound files will play");
      })
      .catch(() => console.log("  speech: could not start Windows speech; only your own sound files will play"));
  } else {
    console.log("  speech: spoken sentences need Windows; only your own sound files will play");
  }

  taps.push((msg) => {
    if (msg.type === "snapshot") {
      // Agents that were removed should not keep stale state.
      const names = new Set(msg.agents.map((a) => a.name));
      for (const name of lastState.keys()) if (!names.has(name)) lastState.delete(name);
      return;
    }
    if (msg.type === "package" && msg.package.state === "waiting") {
      if (announced.has(msg.package.id)) return;
      announced.add(msg.package.id);
      const agent = msg.package.lead;
      const sentence = `${sayable(agent)} has a package for you to review.`;
      queue = queue
        .then(async () => {
          const audio = customSound(agent, "package") ?? (await speak(agent, sentence));
          if (audio) send({ type: "speech", agent, event: "package", text: sentence, rate: audio.rate, channels: audio.channels, audio: audio.pcm.toString("base64") });
        })
        .catch(() => {});
      return;
    }
    if (msg.type !== "state") return;
    const before = lastState.get(msg.agent);
    lastState.set(msg.agent, msg.state);

    let moment: Moment | null = null;
    let sentence = "";
    if (msg.state === "needs_approval" && msg.approvals.length > 0) {
      moment = "needs_approval";
      sentence = `${sayable(msg.agent)} needs approval ${whatFor(msg.approvals[0]!)}`;
    } else if (msg.state === "done" && before !== "done") {
      moment = "done";
      sentence = `${sayable(msg.agent)} is done.`;
    } else if (msg.state === "error" && before !== "error") {
      moment = "error";
      sentence = `${sayable(msg.agent)} hit an error.`;
    }
    if (!moment) return;
    // The first state after start-up is not news.
    if (before === undefined && moment !== "needs_approval") return;

    const now = Date.now();
    if (now - (lastSpoke.get(msg.agent) ?? 0) < MIN_GAP_MS) return;
    lastSpoke.set(msg.agent, now);

    const agent = msg.agent;
    const event = moment;
    queue = queue
      .then(async () => {
        const audio = customSound(agent, event) ?? (await speak(agent, sentence));
        if (!audio) return;
        send({ type: "speech", agent, event, text: sentence, rate: audio.rate, channels: audio.channels, audio: audio.pcm.toString("base64") });
      })
      .catch((e) => console.error(`  speech failed: ${e instanceof Error ? e.message : e}`));
  });
}

// What an approval is for, in a few words. A whole shell command read aloud is
// seven seconds of noise; the details are on the terminal to be read.
function whatFor(approval: { title: string; toolKind: string | null }): string {
  const kind = (approval.toolKind ?? "").toLowerCase();
  if (kind === "execute") return "to run a command.";
  if (kind === "fetch") return "to open a web page.";
  if (kind === "search") return "to search.";
  if (kind === "edit" || kind === "delete" || kind === "move") {
    // "Write body\\Assets\\Scripts\\ShapeMenu.cs" -> "ShapeMenu"
    const name = approval.title.split(/[\\/\s]+/).filter(Boolean).pop() ?? "";
    const spoken = sayable(name.replace(/\.[A-Za-z0-9]+$/, ""), 30);
    return spoken ? `to change ${spoken}.` : "to change a file.";
  }
  const title = sayable(approval.title, 40);
  return title ? `for ${title}.` : ".";
}

// Names and titles as something a voice can read: no paths, symbols or long runs.
function sayable(text: string, max = 40): string {
  const cleaned = text
    .replace(/[\\/]+/g, " ")
    .replace(/[_\-.]+/g, " ")
    .replace(/[^A-Za-z0-9 ,']/g, " ")
    .replace(/\s+/g, " ")
    .trim();
  return cleaned.length > max ? cleaned.slice(0, max).trim() : cleaned;
}

function hash(text: string): number {
  let h = 0;
  for (const c of text) h = (h * 31 + c.charCodeAt(0)) >>> 0;
  return h;
}

async function speak(agent: string, sentence: string): Promise<Audio | null> {
  if (voices.length === 0) return null;
  const h = hash(agent);
  const voice = voices[h % voices.length]!;
  const pitch = PITCHES[Math.floor(h / voices.length) % PITCHES.length]!;
  const pcm = await runPowerShell(SPEAK, { ORRERY_TEXT: sentence, ORRERY_VOICE: voice, ORRERY_PITCH: pitch, ORRERY_RATE: String(RATE) });
  return pcm.length > 0 ? { rate: RATE, channels: 1, pcm } : null;
}

// The text never becomes part of a command line: it travels in the environment
// and PowerShell escapes it before putting it into the speech markup.
const SPEAK = `
Add-Type -AssemblyName System.Speech
$s = New-Object System.Speech.Synthesis.SpeechSynthesizer
$format = New-Object System.Speech.AudioFormat.SpeechAudioFormatInfo([int]$env:ORRERY_RATE, [System.Speech.AudioFormat.AudioBitsPerSample]::Sixteen, [System.Speech.AudioFormat.AudioChannel]::Mono)
$stream = New-Object System.IO.MemoryStream
$s.SetOutputToAudioStream($stream, $format)
try { $s.SelectVoice($env:ORRERY_VOICE) } catch {}
$text = [System.Security.SecurityElement]::Escape($env:ORRERY_TEXT)
$s.SpeakSsml('<speak version="1.0" xmlns="http://www.w3.org/2001/10/synthesis" xml:lang="en-US"><prosody pitch="' + $env:ORRERY_PITCH + '">' + $text + '</prosody></speak>')
$s.Dispose()
$out = [Console]::OpenStandardOutput()
$bytes = $stream.ToArray()
$out.Write($bytes, 0, $bytes.Length)
$out.Flush()
`;

const LIST_VOICES = `
Add-Type -AssemblyName System.Speech
$s = New-Object System.Speech.Synthesis.SpeechSynthesizer
$s.GetInstalledVoices() | Where-Object { $_.Enabled } | ForEach-Object { $_.VoiceInfo.Name }
`;

function runPowerShell(script: string, env: Record<string, string>): Promise<Buffer> {
  return new Promise((resolve, reject) => {
    const child = spawn("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", "-"], {
      env: { ...process.env, ...env },
      stdio: ["pipe", "pipe", "ignore"],
      windowsHide: true,
    });
    const chunks: Buffer[] = [];
    const timer = setTimeout(() => child.kill(), 15000);
    child.stdout.on("data", (chunk: Buffer) => chunks.push(chunk));
    child.on("error", (e) => {
      clearTimeout(timer);
      reject(e);
    });
    child.on("close", (code) => {
      clearTimeout(timer);
      if (code === 0) resolve(Buffer.concat(chunks));
      else reject(new Error(`powershell exited with ${code}`));
    });
    child.stdin.end(script);
  });
}

// The user's own sound for this agent and moment, if they have put one there.
function customSound(agent: string, moment: Moment): Audio | null {
  for (const file of [join(SOUNDS, agent, `${moment}.wav`), join(SOUNDS, `${moment}.wav`)]) {
    if (!existsSync(file)) continue;
    try {
      const audio = readWav(readFileSync(file));
      if (audio) return audio;
      console.error(`  ${file}: not a 16-bit PCM WAV file, ignored`);
    } catch (e) {
      console.error(`  ${file}: ${e instanceof Error ? e.message : e}`);
    }
  }
  return null;
}

// Pulls the samples out of a WAV file. Only plain 16-bit PCM, up to 30 seconds.
function readWav(file: Buffer): Audio | null {
  if (file.length < 44 || file.toString("ascii", 0, 4) !== "RIFF" || file.toString("ascii", 8, 12) !== "WAVE") return null;
  let rate = 0;
  let channels = 0;
  let bits = 0;
  let format = 0;
  for (let at = 12; at + 8 <= file.length; ) {
    const id = file.toString("ascii", at, at + 4);
    const size = file.readUInt32LE(at + 4);
    const body = at + 8;
    if (id === "fmt " && body + 16 <= file.length) {
      format = file.readUInt16LE(body);
      channels = file.readUInt16LE(body + 2);
      rate = file.readUInt32LE(body + 4);
      bits = file.readUInt16LE(body + 14);
    } else if (id === "data") {
      if (format !== 1 || bits !== 16 || channels < 1 || channels > 2 || rate < 8000 || rate > 48000) return null;
      const limit = rate * channels * 2 * 30;
      const end = Math.min(file.length, body + size, body + limit);
      return { rate, channels, pcm: file.subarray(body, end - ((end - body) % (channels * 2))) };
    }
    at = body + size + (size % 2);
  }
  return null;
}
