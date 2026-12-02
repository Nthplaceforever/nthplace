import type { Agent } from "./agent.ts";
import type { BrainMessage } from "./protocol.ts";
import { agentUsage } from "./usage.ts";

// The cache timer: how long each agent's conversation stays cheap to prompt.
//
// After an agent replies, the service keeps its conversation stored for a time
// (an hour for a main conversation on a subscription, five minutes otherwise).
// A prompt inside that time reads the stored copy, which is the cheapest thing
// an agent does. A prompt after it stores the whole conversation again, which
// for a long one costs as much as dozens of ordinary replies. So the time left
// is worth seeing: it says when to answer an agent, and when a fresh start has
// become free.
//
// Viewers are told, for each agent, how long ago it last replied, how long its
// conversation is kept, and how large it is. They count down by themselves from
// there (`idleSeconds` is the brain's own measure at the moment of sending, so a
// viewer whose clock is wrong still counts right). It is sent when an agent's
// turn ends, to a viewer when it connects, and every few minutes so that a
// viewer never drifts far.

type CacheMessage = Extract<BrainMessage, { type: "cache" }>;

let agents: Map<string, Agent> = new Map();

export function cacheMessage(agent: Agent, now = Date.now()): CacheMessage {
  const used = agentUsage(agent.name, agent.sessionId, undefined, undefined, agent.kind);
  return {
    type: "cache",
    agent: agent.name,
    // -1: it has not replied yet, so there is nothing stored to run out. Also -1
    // for the other programs: how long Gemini keeps a conversation stored is not
    // published, and Kiro reports no tokens, so no timer is shown for them.
    idleSeconds: used.lastAt && agent.kind === "claude" ? Math.max(0, Math.round((now - used.lastAt) / 1000)) : -1,
    keptMinutes: used.keptMinutes,
    context: used.context,
  };
}

// What a viewer is told when it connects.
export function cacheHello(): CacheMessage[] {
  return [...agents.values()].map((agent) => cacheMessage(agent));
}

export function startCache(all: Map<string, Agent>, send: (message: BrainMessage) => void, taps: ((msg: BrainMessage) => void)[]): void {
  agents = all;
  const before = new Map<string, string>();
  taps.push((msg) => {
    if (msg.type !== "state") return;
    const was = before.get(msg.agent);
    before.set(msg.agent, msg.state);
    // A turn has ended, or a conversation has just started: the clock starts again.
    const rested = msg.state === "done" || msg.state === "idle" || msg.state === "error";
    if (!rested || was === msg.state) return;
    const name = msg.agent;
    // A moment later: the agent program writes the reply to its file after it is sent.
    setTimeout(() => {
      const agent = agents.get(name);
      if (agent) send(cacheMessage(agent));
    }, 1500).unref();
  });
  setInterval(() => {
    for (const agent of agents.values()) send(cacheMessage(agent));
  }, 5 * 60_000).unref();
}
