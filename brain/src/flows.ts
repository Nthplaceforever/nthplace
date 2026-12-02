// Delta-flow maps: the PC's checker.
//
// A map is one JSON file (docs/delta-flow.md): the points of a system, who is
// responsible for each, how data moves between them, and the story in steps.
// The headset reads the same file with body/Assets/Scripts/Flow/FlowFile.cs;
// the two must agree on what a good map is. This one is the stricter of the
// two, because it is where a map made by an agent will be checked before
// anyone sees it: every problem is named by where it is, unknown fields are
// problems, and a map that claims to describe something real must say where
// each fact comes from.
//
// Nothing here is wired into the running brain yet. It is a pure function and
// its test.

export const FLOW_FORMAT = 1;
export const FLOW_KINDS = ["source", "step", "check", "store", "fault", "outcome"];
export const FLOW_CAPS = {
  nodes: 40,
  links: 80,
  steps: 30,
  sources: 12,
  label: 28,
  owner: 24,
  linkLabel: 28,
  title: 64,
  text: 420,
  owners: 6,
  files: 8,
  file: 120,
};

export interface FlowSource { id: string; title: string; url: string }
export interface FlowNode { id: string; label: string; kind: string; owner: string; at: number[]; note: string; cite: string; side?: string; files?: string[]; inside?: string }
export interface FlowLink { from: string; to: string; label: string; kind: string }
export interface FlowStep { title: string; text: string; time: string; cite: string; nodes: string[]; links: string[] }
export interface Flow { format: number; id: string; name: string; summary: string; sources: FlowSource[]; nodes: FlowNode[]; links: FlowLink[]; steps: FlowStep[] }

export interface FlowCheck { ok: boolean; flow?: Flow; problems: string[]; warnings: string[] }

export interface FlowOptions {
  // A map of something that really happened: every point and step must name a source.
  sourced?: boolean;
}

const isText = (v: unknown): v is string => typeof v === "string";
const isList = (v: unknown): v is unknown[] => Array.isArray(v);
const isRecord = (v: unknown): v is Record<string, unknown> => typeof v === "object" && v !== null && !Array.isArray(v);

// The headset's font covers basic Latin only; anything else shows as "?".
function plain(s: string): boolean {
  for (const c of s) {
    const code = c.codePointAt(0) ?? 0;
    if (code < 32 || code > 126) return false;
  }
  return true;
}

export function checkFlowText(text: string, options: FlowOptions = {}): FlowCheck {
  const problems: string[] = [];
  const warnings: string[] = [];
  let raw: unknown;
  try {
    raw = JSON.parse(text);
  } catch (e) {
    return { ok: false, problems: ["not JSON: " + (e as Error).message], warnings };
  }
  if (!isRecord(raw)) return { ok: false, problems: ["the file must be one object"], warnings };

  const known = (where: string, thing: Record<string, unknown>, fields: string[]) => {
    for (const key of Object.keys(thing)) if (!fields.includes(key)) problems.push(`${where}: unknown field "${key}"`);
  };
  const words = (where: string, v: unknown, most: number, needed: boolean): string => {
    if (v === undefined || v === "") {
      if (needed) problems.push(`${where}: is needed`);
      return "";
    }
    if (!isText(v)) { problems.push(`${where}: must be text`); return ""; }
    if (!plain(v)) problems.push(`${where}: only plain letters, digits and punctuation can be shown (no accents, dashes or curly quotes)`);
    if (v.length > most) problems.push(`${where}: ${v.length} characters, the most is ${most}`);
    return v;
  };

  known("the map", raw, ["format", "id", "name", "summary", "sources", "nodes", "links", "steps"]);
  if (raw.format !== FLOW_FORMAT) problems.push(`format: must be ${FLOW_FORMAT}`);
  const id = words("id", raw.id, 40, true);
  if (id && !/^[a-z0-9][a-z0-9-]*$/.test(id)) problems.push("id: small letters, digits and hyphens only");
  const name = words("name", raw.name, FLOW_CAPS.title, true);
  const summary = words("summary", raw.summary, FLOW_CAPS.text, true);

  const sources: FlowSource[] = [];
  const sourceIds = new Set<string>();
  const rawSources = raw.sources === undefined ? [] : raw.sources;
  if (!isList(rawSources)) problems.push("sources: must be a list");
  else {
    if (rawSources.length > FLOW_CAPS.sources) problems.push(`sources: ${rawSources.length}, the most is ${FLOW_CAPS.sources}`);
    rawSources.forEach((s, i) => {
      const where = `sources[${i}]`;
      if (!isRecord(s)) { problems.push(`${where}: must be an object`); return; }
      known(where, s, ["id", "title", "url"]);
      const sid = words(`${where}.id`, s.id, 24, true);
      const title = words(`${where}.title`, s.title, 110, true);
      const url = words(`${where}.url`, s.url, 300, true);
      if (url && !/^https:\/\//.test(url)) problems.push(`${where}.url: must start with https://`);
      if (sid && sourceIds.has(sid)) problems.push(`${where}.id: "${sid}" is used twice`);
      sourceIds.add(sid);
      sources.push({ id: sid, title, url });
    });
  }
  const cited = (where: string, v: unknown): string => {
    const c = words(where, v, 24, options.sourced === true);
    if (c && !sourceIds.has(c)) problems.push(`${where}: there is no source called "${c}"`);
    return c;
  };

  const nodes: FlowNode[] = [];
  const nodeIds = new Set<string>();
  if (!isList(raw.nodes) || raw.nodes.length === 0) problems.push("nodes: a list with at least one point is needed");
  else {
    if (raw.nodes.length > FLOW_CAPS.nodes) problems.push(`nodes: ${raw.nodes.length}, the most is ${FLOW_CAPS.nodes}`);
    raw.nodes.forEach((n, i) => {
      const where = `nodes[${i}]`;
      if (!isRecord(n)) { problems.push(`${where}: must be an object`); return; }
      known(where, n, ["id", "label", "kind", "owner", "at", "note", "cite", "side", "files", "inside"]);
      const nid = words(`${where}.id`, n.id, 24, true);
      const at = isText(n.id) && n.id ? `node "${n.id}"` : where;
      if (nid && nodeIds.has(nid)) problems.push(`${at}: the id is used twice`);
      nodeIds.add(nid);
      const label = words(`${at}.label`, n.label, FLOW_CAPS.label, true);
      const kind = words(`${at}.kind`, n.kind, 12, true);
      if (kind && !FLOW_KINDS.includes(kind)) problems.push(`${at}.kind: "${kind}" is not one of ${FLOW_KINDS.join(", ")}`);
      const owner = words(`${at}.owner`, n.owner, FLOW_CAPS.owner, true);
      const note = words(`${at}.note`, n.note, FLOW_CAPS.text, false);
      const cite = cited(`${at}.cite`, n.cite);
      const side = n.side === undefined ? "" : words(`${at}.side`, n.side, 5, false);
      if (side && side !== "above" && side !== "below") problems.push(`${at}.side: must be above or below`);
      // The files or folders of the project that this point stands for.
      const files: string[] = [];
      if (n.files !== undefined) {
        if (!isList(n.files)) problems.push(`${at}.files: must be a list`);
        else {
          if (n.files.length > FLOW_CAPS.files) problems.push(`${at}.files: ${n.files.length}, the most is ${FLOW_CAPS.files}`);
          n.files.forEach((f, k) => {
            const path = words(`${at}.files[${k}]`, f, FLOW_CAPS.file, true);
            if (!path) return;
            if (path.startsWith("/") || path.includes("\\") || /^[A-Za-z]:/.test(path) || path.split("/").includes("..")) problems.push(`${at}.files[${k}]: write it from the project's own folder with forward slashes, like src/server.ts`);
            else files.push(path);
          });
        }
      }
      // Another map that shows this point in detail (levels.ts checks that it is there).
      const inside = n.inside === undefined ? "" : words(`${at}.inside`, n.inside, 40, false);
      if (inside && !/^[a-z0-9][a-z0-9-]*$/.test(inside)) problems.push(`${at}.inside: must be a map's id (small letters, digits and hyphens)`);
      if (inside && inside === id) problems.push(`${at}.inside: a point cannot open the map it is on`);
      let place = [0, 0.5, 0];
      if (!isList(n.at) || n.at.length !== 3 || !n.at.every((v) => typeof v === "number" && Number.isFinite(v))) problems.push(`${at}.at: must be three numbers`);
      else {
        place = n.at as number[];
        const [x = 0, y = 0, z = 0] = place;
        if (x < -1 || x > 1) problems.push(`${at}.at: x must be from -1 to 1`);
        if (y < 0 || y > 1) problems.push(`${at}.at: y must be from 0 to 1`);
        if (z < 0 || z > 1) problems.push(`${at}.at: z must be from 0 to 1`);
      }
      nodes.push({ id: nid, label, kind, owner, at: place, note, cite, side, files, inside });
    });
  }
  const owners = new Set(nodes.map((n) => n.owner).filter(Boolean));
  if (owners.size > FLOW_CAPS.owners) problems.push(`owners: ${owners.size} different ones, the most is ${FLOW_CAPS.owners} (there are that many colours)`);

  const links: FlowLink[] = [];
  const linkKeys = new Set<string>();
  const rawLinks = raw.links === undefined ? [] : raw.links;
  if (!isList(rawLinks)) problems.push("links: must be a list");
  else {
    if (rawLinks.length > FLOW_CAPS.links) problems.push(`links: ${rawLinks.length}, the most is ${FLOW_CAPS.links}`);
    rawLinks.forEach((l, i) => {
      const where = `links[${i}]`;
      if (!isRecord(l)) { problems.push(`${where}: must be an object`); return; }
      known(where, l, ["from", "to", "label", "kind"]);
      const from = words(`${where}.from`, l.from, 24, true);
      const to = words(`${where}.to`, l.to, 24, true);
      const key = `${from}>${to}`;
      if (from && !nodeIds.has(from)) problems.push(`link ${key}: there is no point called "${from}"`);
      if (to && !nodeIds.has(to)) problems.push(`link ${key}: there is no point called "${to}"`);
      if (from && from === to) problems.push(`link ${key}: joins a point to itself`);
      if (linkKeys.has(key)) problems.push(`link ${key}: is there twice`);
      linkKeys.add(key);
      const label = words(`link ${key}.label`, l.label, FLOW_CAPS.linkLabel, false);
      const kind = l.kind === undefined ? "data" : words(`link ${key}.kind`, l.kind, 8, true);
      if (kind !== "data" && kind !== "fault") problems.push(`link ${key}.kind: must be data or fault`);
      links.push({ from, to, label, kind });
    });
  }

  const steps: FlowStep[] = [];
  const rawSteps = raw.steps === undefined ? [] : raw.steps;
  if (!isList(rawSteps)) problems.push("steps: must be a list");
  else {
    if (rawSteps.length > FLOW_CAPS.steps) problems.push(`steps: ${rawSteps.length}, the most is ${FLOW_CAPS.steps}`);
    rawSteps.forEach((s, i) => {
      const where = `steps[${i}]`;
      if (!isRecord(s)) { problems.push(`${where}: must be an object`); return; }
      known(where, s, ["title", "text", "time", "cite", "nodes", "links"]);
      const title = words(`${where}.title`, s.title, FLOW_CAPS.title, true);
      const body = words(`${where}.text`, s.text, FLOW_CAPS.text, true);
      const time = words(`${where}.time`, s.time, 48, false);
      const cite = cited(`${where}.cite`, s.cite);
      const lit: string[] = [];
      const run: string[] = [];
      if (!isList(s.nodes) || s.nodes.length === 0) problems.push(`${where}.nodes: name at least one point`);
      else for (const n of s.nodes) {
        if (!isText(n) || !nodeIds.has(n)) problems.push(`${where}.nodes: there is no point called "${String(n)}"`);
        else lit.push(n);
      }
      const stepLinks = s.links === undefined ? [] : s.links;
      if (!isList(stepLinks)) problems.push(`${where}.links: must be a list`);
      else for (const k of stepLinks) {
        if (!isText(k) || !linkKeys.has(k)) problems.push(`${where}.links: there is no link "${String(k)}" (write it as from>to)`);
        else {
          run.push(k);
          const [from = "", to = ""] = k.split(">");
          if (!lit.includes(from) || !lit.includes(to)) problems.push(`${where}.links: "${k}" is lit but one of its ends is not in this step's nodes`);
        }
      }
      steps.push({ title, text: body, time, cite, nodes: lit, links: run });
    });
  }

  // Things that are allowed but probably a slip.
  for (const n of nodes) {
    if (n.id && !links.some((l) => l.from === n.id || l.to === n.id)) warnings.push(`node "${n.id}": nothing flows into or out of it`);
    if (n.id && steps.length > 0 && !steps.some((s) => s.nodes.includes(n.id))) warnings.push(`node "${n.id}": no step shows it`);
    if (!n.note) warnings.push(`node "${n.id}": has no note to read when it is picked`);
  }
  for (const l of links) {
    const key = `${l.from}>${l.to}`;
    if (steps.length > 0 && !steps.some((s) => s.links.includes(key))) warnings.push(`link ${key}: no step shows it`);
  }
  // Two points whose labels would lie on each other, seen from the front.
  nodes.forEach((one, a) => {
    for (const other of nodes.slice(a + 1)) {
      const dx = Math.abs((one.at[0] ?? 0) - (other.at[0] ?? 0)), dy = Math.abs((one.at[1] ?? 0) - (other.at[1] ?? 0));
      if (dx < 0.18 && dy < 0.12) problems.push(`nodes "${one.id}" and "${other.id}": too close together to read (move one at least 0.18 sideways or 0.12 up)`);
    }
  });

  if (problems.length > 0) return { ok: false, problems, warnings };
  return { ok: true, flow: { format: FLOW_FORMAT, id, name, summary, sources, nodes, links, steps }, problems, warnings };
}

// Maps that open into each other: a point's `inside` names another map. Says
// what is wrong with a set of maps taken together, and which are the tops
// (the ones no point opens).
export function checkFlowLevels(flows: Flow[]): { problems: string[]; tops: string[] } {
  const problems: string[] = [];
  const byId = new Map<string, Flow>();
  for (const f of flows) {
    if (byId.has(f.id)) problems.push(`two maps are called "${f.id}"`);
    byId.set(f.id, f);
  }
  const opened = new Set<string>();
  for (const f of flows) for (const n of f.nodes) {
    if (!n.inside) continue;
    if (!byId.has(n.inside)) problems.push(`map "${f.id}", node "${n.id}": there is no map called "${n.inside}" to step into`);
    else opened.add(n.inside);
  }
  // Stepping in must always end: no map may be reached from itself.
  const reaches = (from: string, target: string, seen: Set<string>): boolean => {
    for (const n of byId.get(from)?.nodes ?? []) {
      if (!n.inside || !byId.has(n.inside)) continue;
      if (n.inside === target) return true;
      if (seen.has(n.inside)) continue;
      seen.add(n.inside);
      if (reaches(n.inside, target, seen)) return true;
    }
    return false;
  };
  for (const f of byId.values()) if (reaches(f.id, f.id, new Set())) problems.push(`map "${f.id}": stepping inside leads back to itself`);
  return { problems, tops: [...byId.keys()].filter((k) => !opened.has(k)) };
}
