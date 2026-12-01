// Who leads whom: the bookkeeping behind team.ts, as plain functions with no
// files, processes or agents in them, so it can be checked on its own
// (test/team.test.mjs).
//
// A team is a lead and the workers it created with @task. A worker belongs to
// that lead and to no other; which repository it works in says nothing about
// whose it is, so two leads may share one.

// Lead name -> the names of its workers. Leads stay in the order they were made.
export type Teams = Map<string, string[]>;

export type TeamList = { lead: string; workers: string[] }[];

export const NAME = /^[A-Za-z0-9_-]{1,32}$/;
export const MAX_WORKERS = 6; // per team

export function isLead(teams: Teams, name: string): boolean {
  return teams.has(name);
}

// The lead a worker belongs to, or null for a lead or an ordinary agent.
export function leadOf(teams: Teams, worker: string): string | null {
  for (const [lead, workers] of teams) if (workers.includes(worker)) return lead;
  return null;
}

export function workersOf(teams: Teams, lead: string): string[] {
  return [...(teams.get(lead) ?? [])];
}

export function teamList(teams: Teams): TeamList {
  return [...teams].map(([lead, workers]) => ({ lead, workers: [...workers] }));
}

// Makes an agent a lead, keeping its team if it already is one. An agent that
// was another lead's worker leaves that team; the old lead is returned.
export function addLead(teams: Teams, name: string): string | null {
  if (teams.has(name)) return null;
  const was = leadOf(teams, name);
  if (was) removeWorker(teams, name);
  teams.set(name, []);
  return was;
}

// Removes one team and no other. Returns the workers it had, or null if the
// agent was not a lead.
export function removeLead(teams: Teams, name: string): string[] | null {
  const workers = teams.get(name);
  if (!workers) return null;
  teams.delete(name);
  return workers;
}

export function removeWorker(teams: Teams, worker: string): boolean {
  let removed = false;
  for (const workers of teams.values()) {
    const at = workers.indexOf(worker);
    if (at < 0) continue;
    workers.splice(at, 1);
    removed = true;
  }
  return removed;
}

// Whether a lead may hand a task to this name. `exists`: an agent of that name
// is running. A refusal is a line to send back to the lead.
export function checkTask(teams: Teams, lead: string, worker: string, exists: boolean): { ok: true; isNew: boolean } | { ok: false; problem: string } {
  const no = (problem: string) => ({ ok: false as const, problem });
  if (!teams.has(lead)) return no(`"${lead}" is not a lead.`);
  if (!NAME.test(worker)) return no(`"${worker}" is not a usable worker name.`);
  if (worker === lead) return no(`"${worker}" is your own name; pick another for the worker.`);
  if (teams.has(worker)) return no(`"${worker}" is the name of another lead; pick another name.`);
  const owner = leadOf(teams, worker);
  if (owner && owner !== lead) return no(`"${worker}" is already a worker of the lead "${owner}"; pick another name.`);
  if (owner === lead && exists) return { ok: true, isNew: false };
  if (exists) return no(`"${worker}" is an existing agent that is not one of your workers; pick another name.`);
  // A worker of this lead that is gone is started again without counting twice.
  if (workersOf(teams, lead).filter((w) => w !== worker).length >= MAX_WORKERS) return no(`You already have ${MAX_WORKERS} workers; reuse one.`);
  return { ok: true, isNew: true };
}

// Records that a lead created a worker. False if that is not allowed.
export function addWorker(teams: Teams, lead: string, worker: string): boolean {
  const workers = teams.get(lead);
  if (!workers || worker === lead || teams.has(worker)) return false;
  const owner = leadOf(teams, worker);
  if (owner) return owner === lead;
  workers.push(worker);
  return true;
}

// The request a lead's @allow, @deny or @ask names, if that lead may decide it:
// only requests of its own workers.
export function routeDecision<D extends { worker: string }>(teams: Teams, lead: string, id: string, waiting: ReadonlyMap<string, D>): { ok: true; decision: D } | { ok: false; problem: string } {
  const decision = waiting.get(id);
  if (!decision) return { ok: false, problem: `There is no request ${id} waiting.` };
  if (leadOf(teams, decision.worker) !== lead) return { ok: false, problem: `Request ${id} is not from one of your workers, so you cannot decide it.` };
  return { ok: true, decision };
}

// The waiting requests a lead has to be shown or may still decide.
export function decisionsFor<D extends { worker: string }>(teams: Teams, lead: string, waiting: ReadonlyMap<string, D>): D[] {
  return [...waiting.values()].filter((d) => leadOf(teams, d.worker) === lead);
}

// The lead whose package has this id.
export function packageLead(packages: ReadonlyMap<string, { id: string }>, id: string): string | null {
  for (const [lead, pack] of packages) if (pack.id === id) return lead;
  return null;
}

// Drops every name that no longer has an agent: a lead takes its team with it
// (its workers become ordinary agents), a worker just leaves its team.
export function prune(teams: Teams, exists: (name: string) => boolean): { leads: { lead: string; workers: string[] }[]; workers: string[] } {
  const gone = { leads: [] as { lead: string; workers: string[] }[], workers: [] as string[] };
  for (const [lead, workers] of [...teams]) {
    for (const worker of [...workers]) {
      if (exists(worker)) continue;
      removeWorker(teams, worker);
      gone.workers.push(worker);
    }
    if (exists(lead)) continue;
    gone.leads.push({ lead, workers: removeLead(teams, lead)! });
  }
  return gone;
}

// Reads what team.json holds. The current form is "teams": [{ lead, workers }].
// The older form named one lead, "lead": "x", and no workers; it loads as that
// lead with an empty team. "lead" is still written beside "teams" for an older
// brain, so a lead found only there is added too. A name is used once: leads
// first, then each worker for the first team that lists it.
export function readTeams(saved: unknown): Teams {
  const teams: Teams = new Map();
  if (!saved || typeof saved !== "object") return teams;
  const file = saved as { lead?: unknown; teams?: unknown };
  const usable = (name: unknown): name is string => typeof name === "string" && NAME.test(name);
  const listed = (Array.isArray(file.teams) ? file.teams : []).filter((t): t is { lead: string; workers?: unknown } => !!t && typeof t === "object" && usable((t as { lead?: unknown }).lead));
  for (const team of listed) if (!teams.has(team.lead)) teams.set(team.lead, []);
  if (usable(file.lead) && !teams.has(file.lead) && !listed.some((t) => Array.isArray(t.workers) && t.workers.includes(file.lead))) teams.set(file.lead, []);
  for (const team of listed) {
    if (!Array.isArray(team.workers)) continue;
    for (const worker of team.workers) if (usable(worker) && teams.get(team.lead)!.length < MAX_WORKERS) addWorker(teams, team.lead, worker);
  }
  return teams;
}

// The one-time move from the older form of team.json, which named a lead and no
// workers: a worker was then any agent with its own copy of the lead's
// repository. Chooses which agents the lead keeps, from every agent that is
// running, oldest first; `home` is the repository an agent's own copy was made
// from, null without one. `left`: those over the limit. Null when there is
// nothing to move: the file already has "teams" (even an empty list), it names no
// lead, that lead is not running, or its repository is not known.
export function chooseAdopted(saved: unknown, teams: Teams, agents: { name: string; home: string | null }[], leadRepo: string | null): { lead: string; adopted: string[]; left: string[] } | null {
  if (!saved || typeof saved !== "object" || "teams" in saved) return null;
  const lead = (saved as { lead?: unknown }).lead;
  if (typeof lead !== "string" || !teams.has(lead) || !leadRepo || !agents.some((a) => a.name === lead)) return null;
  const folder = (path: string) => path.replace(/\\/g, "/").replace(/\/+$/, "").toLowerCase();
  const counted = agents.filter((a) => a.name !== lead && a.name !== "guide" && !teams.has(a.name) && NAME.test(a.name) && a.home !== null && folder(a.home) === folder(leadRepo)).map((a) => a.name);
  return { lead, adopted: counted.slice(0, MAX_WORKERS), left: counted.slice(MAX_WORKERS) };
}

// The team message viewers get. `about`: the lead an event concerns; without
// one, "lead" and "workers" show the first team, for viewers that know only one.
export function teamFields(teams: Teams, about?: string): { lead: string; workers: string[]; teams: TeamList } {
  const lead = about !== undefined && teams.has(about) ? about : (teams.keys().next().value ?? "");
  return { lead, workers: workersOf(teams, lead), teams: teamList(teams) };
}

// The line shown when a lead stops being one.
export function teamEndedNotice(lead: string, workers: string[], gone: boolean): string {
  const what = gone ? `The lead ${lead} was removed` : `${lead} is no longer a lead`;
  if (!workers.length) return `${what}. It had no workers.`;
  const many = workers.length > 1;
  return `${what}. ${many ? "Its workers" : "Its worker"} ${workers.join(", ")} ${many ? "stay as ordinary agents in their own copies" : "stays as an ordinary agent in its own copy"}.`;
}
