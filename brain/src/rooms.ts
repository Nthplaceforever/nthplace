import { existsSync, lstatSync, mkdirSync, readdirSync, readFileSync, rmSync, watch, writeFileSync } from "node:fs";
import { basename, join } from "node:path";
import { fileURLToPath } from "node:url";
import { DIR } from "./store.ts";

// Rooms: the space around the user and the agents, each built from a recipe
// (one JSON file; the format is docs/rooms-plan.md section 1). A recipe is
// data, never code. This file
//
//  - checks a recipe (`checkRoom`) and writes its problems in plain words, each
//    with the path of the field, for people and for the agent that wrote it;
//  - keeps the library: the built-in rooms in brain/rooms and the ones the
//    user kept in ~/.nthplace/rooms;
//  - watches the draft, the one file a room is being written in, and sends
//    each good revision to the viewers that asked to watch.
//
// A bad recipe is refused whole. Nothing is trimmed silently: a number outside
// its range is clamped and a warning says so, anything else wrong is an error.
//
// The headset checks everything again; it trusts nothing from here.

export const FORMAT = 1;
// A room with its own meshes and paths is bigger than one made of named shapes.
export const MAX_BYTES = 256 * 1024;
const MOST_STARS = 10_000; // field plus band
const BUDGET = 100;
const STAR_CEILING = 0.7;
// Hard caps on geometry (docs/rooms-plan.md 1.12). The headset has the same
// numbers in RoomRecipe.cs; change both together.
const MOST_TRIANGLES = 120_000; // after mirroring
const MOST_COPIES = 3000; // after mirroring
const MOST_LIT_TRIANGLES = 20_000; // of those, with `lit` shading
const MOST_DRAW_CALLS = 24;
const MOST_PARTICLES = 1500;
const MOST_PARTICLE_COVER = 0.05;
const MOST_POINTS = 2; // point lights
const BEDS = ["wind", "fire", "crickets", "rain", "stream", "hum", "chimes"];
// What a particle kind is like when the recipe does not say.
const KINDS: Record<string, { color: number[]; velocity: number[]; wander: number; twinkle: number }> = {
  ember: { color: [1, 0.45, 0.1], velocity: [0, 0.5, 0], wander: 0.1, twinkle: 0.5 },
  firefly: { color: [0.75, 0.9, 0.35], velocity: [0, 0, 0], wander: 0.4, twinkle: 0.9 },
  snow: { color: [0.8, 0.85, 0.9], velocity: [0, -0.3, 0], wander: 0.15, twinkle: 0 },
  dust: { color: [0.4, 0.38, 0.35], velocity: [0.03, 0.01, 0], wander: 0.1, twinkle: 0.2 },
};
const MOST_GLOW = 2.5; // cover of `blend: add` geometry
const SPLIT_ABOVE = 10_000; // a layer with more triangles is drawn as four
const REACH = 60; // nothing further than this from the centre
const SHAPES = ["box", "frame", "cylinder", "cone", "ball", "crystal", "ring", "card", "blade", "tree", "mesh", "tube", "terrain"];
// Shapes whose form is given as data in the recipe, not named. The headset has
// the same limits in RoomRecipe.cs; change both together.
const MESH_MOST_VERTICES = 2000; // per layer
const MESH_MOST_TRIANGLES = 4000; // per layer, before copies
const MESH_REACH = 40; // a mesh's own points, in metres before `size`
const TUBE_MOST_POINTS = 64;
const TERRAIN_MOST_RESOLUTION = 64; // rings; a terrain has 4 x resolution x (2 x resolution - 1) triangles
const TERRAIN_WIDEST = 120; // a terrain's size x and z; everything else is 40 at most
const PATTERNS = ["none", "stripes", "checker", "noise", "rings", "gradient"];

// Sections of the format that this version cannot build yet. A recipe that
// has one is refused, because the headset would silently leave it out.
const NOT_YET = ["agents"];

export type RoomCheck = {
  ok: boolean;
  errors: string[];
  warnings: string[];
  cost: number;
  // Every field present, defaults filled in, numbers inside their ranges.
  recipe: Record<string, unknown> | null;
};

type Notes = { errors: string[]; warnings: string[] };
type Fields = Record<string, unknown>;

function isObject(value: unknown): value is Fields {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}

// The object at `path`, or an empty one if it was left out. Anything in it
// that the format does not name is an error.
function section(value: unknown, path: string, allowed: string[], notes: Notes): Fields {
  if (value === undefined) return {};
  if (!isObject(value)) {
    notes.errors.push(`${path || "the recipe"} must be an object: { ... }`);
    return {};
  }
  for (const key of Object.keys(value)) {
    if (!allowed.includes(key)) notes.errors.push(`${path ? path + "." : ""}${key} is not a field of the format`);
  }
  return value;
}

function number(o: Fields, key: string, path: string, low: number, high: number, fallback: number, notes: Notes, whole = false): number {
  const value = o[key];
  const at = `${path}.${key}`.replace(/^\./, "");
  if (value === undefined) return fallback;
  if (typeof value !== "number" || !Number.isFinite(value)) {
    notes.errors.push(`${at} must be a number`);
    return fallback;
  }
  if (whole && !Number.isInteger(value)) {
    notes.errors.push(`${at} must be a whole number`);
    return fallback;
  }
  if (value < low || value > high) {
    const kept = Math.min(high, Math.max(low, value));
    notes.warnings.push(`${at} ${value} is outside ${low} to ${high}; using ${kept}`);
    return kept;
  }
  return value;
}

function colour(value: unknown, at: string, low: number, high: number, fallback: number[], notes: Notes): number[] {
  if (value === undefined) return fallback;
  if (!Array.isArray(value) || value.length !== 3 || value.some((v) => typeof v !== "number" || !Number.isFinite(v))) {
    notes.errors.push(`${at} must be a colour: [r, g, b], each a number`);
    return fallback;
  }
  return (value as number[]).map((v) => {
    if (v >= low && v <= high) return v;
    const kept = Math.min(high, Math.max(low, v));
    notes.warnings.push(`${at} has ${v}, outside ${low} to ${high}; using ${kept}`);
    return kept;
  });
}

function text(o: Fields, key: string, least: number, most: number, fallback: string | null, notes: Notes): string {
  const value = o[key];
  if (value === undefined && fallback !== null) return fallback;
  if (typeof value !== "string" || value.length < least || value.length > most) {
    notes.errors.push(`${key} must be text of ${least} to ${most} characters`);
    return fallback ?? "";
  }
  return value;
}

// A list of objects, each checked by `one`. Left out is an empty list.
function list<T>(value: unknown, at: string, most: number, notes: Notes, one: (item: Fields, at: string) => T): T[] {
  if (value === undefined) return [];
  if (!Array.isArray(value)) {
    notes.errors.push(`${at} must be a list: [ ... ]`);
    return [];
  }
  if (value.length > most) notes.errors.push(`${at} has ${value.length} entries; the most is ${most}`);
  const made: T[] = [];
  value.slice(0, most).forEach((item, i) => {
    if (!isObject(item)) notes.errors.push(`${at}[${i}] must be an object: { ... }`);
    else made.push(one(item, `${at}[${i}]`));
  });
  return made;
}

function rising(stops: { at: number }[], at: string, notes: Notes): void {
  for (let i = 1; i < stops.length; i++) {
    if (stops[i]!.at <= stops[i - 1]!.at) notes.errors.push(`${at}[${i}].at must be higher than the one before it`);
  }
}

// One of a few words. Left out is `fallback`.
function choice(o: Fields, key: string, path: string, allowed: string[], fallback: string, notes: Notes): string {
  const value = o[key];
  if (value === undefined) return fallback;
  if (typeof value !== "string" || !allowed.includes(value)) {
    notes.errors.push(`${path}.${key} must be one of: ${allowed.join(", ")}`);
    return fallback;
  }
  return value;
}

// Three numbers: a point or a size.
function point(value: unknown, at: string, low: number, high: number, fallback: number[], notes: Notes, whole = false): number[] {
  if (value === undefined) return fallback;
  if (!Array.isArray(value) || value.length !== 3 || value.some((v) => typeof v !== "number" || !Number.isFinite(v) || (whole && !Number.isInteger(v)))) {
    notes.errors.push(`${at} must be three ${whole ? "whole " : ""}numbers: [x, y, z]`);
    return fallback;
  }
  return (value as number[]).map((v) => {
    if (v >= low && v <= high) return v;
    const kept = Math.min(high, Math.max(low, v));
    notes.warnings.push(`${at} has ${v}, outside ${low} to ${high}; using ${kept}`);
    return kept;
  });
}

// A flat list of numbers, `per` to an item (three for a point): [x, y, z, x, y, z, ...].
// Unity cannot read a list of lists, so the format never has one. Gives [] when
// anything is wrong, with the problem named; numbers outside their range are
// errors here, not clamped, because a mesh nudged point by point is not the
// mesh that was meant.
function numbers(value: unknown, at: string, per: number, least: number, most: number, low: number, high: number, whole: boolean, what: string, notes: Notes): number[] {
  if (value === undefined) return [];
  if (!Array.isArray(value)) {
    notes.errors.push(`${at} must be a flat list of numbers: [${per === 3 ? "x, y, z, x, y, z" : "a, b, c, a, b, c"}, ...]`);
    return [];
  }
  if (value.some((v) => Array.isArray(v))) {
    notes.errors.push(`${at} must be one flat list: write [x, y, z, x, y, z, ...], not [[x, y, z], ...]`);
    return [];
  }
  if (value.length % per !== 0) {
    notes.errors.push(`${at} has ${value.length} numbers; it must be a multiple of ${per}`);
    return [];
  }
  const items = value.length / per;
  if (items > most) {
    notes.errors.push(`${at} has ${items} ${what}; the most is ${most}`);
    return [];
  }
  if (items < least) {
    notes.errors.push(`${at} has ${items} ${what}; it needs at least ${least}`);
    return [];
  }
  for (let i = 0; i < value.length; i++) {
    const v = value[i];
    if (typeof v !== "number" || !Number.isFinite(v)) {
      notes.errors.push(`${at}[${i}] must be a number`);
      return [];
    }
    if (whole && !Number.isInteger(v)) {
      notes.errors.push(`${at}[${i}] must be a whole number`);
      return [];
    }
    if (v < low || v > high) {
      notes.errors.push(`${at}[${i}] is ${v}, outside ${low} to ${high}`);
      return [];
    }
  }
  return value as number[];
}

// A colour that may be left out, which `[]` also means.
function optionalColour(value: unknown, at: string, notes: Notes): number[] {
  if (Array.isArray(value) && value.length === 0) return [];
  return colour(value, at, 0, 1, [], notes);
}

// Points along a tube's path, smoothed (centripetal Catmull-Rom), `steps` to
// each span. The headset makes the same points (RoomShape.TubeCurve).
export function tubeCurve(path: number[], closed: boolean, steps: number): number[][] {
  const n = path.length / 3;
  if (n < 2) return [];
  const at = (i: number) => [path[3 * i]!, path[3 * i + 1]!, path[3 * i + 2]!];
  const get = (i: number): number[] => {
    if (closed) return at(((i % n) + n) % n);
    if (i < 0) return at(0).map((v, k) => 2 * v - at(1)[k]!);
    if (i >= n) return at(n - 1).map((v, k) => 2 * v - at(n - 2)[k]!);
    return at(i);
  };
  const spans = closed ? n : n - 1;
  const out: number[][] = [];
  for (let s = 0; s < spans; s++) {
    const p = [get(s - 1), get(s), get(s + 1), get(s + 2)];
    const last = !closed && s === spans - 1 ? steps : steps - 1;
    for (let k = 0; k <= last; k++) out.push(catmullRom(p[0]!, p[1]!, p[2]!, p[3]!, k / steps));
  }
  return out;
}

function catmullRom(p0: number[], p1: number[], p2: number[], p3: number[], u: number): number[] {
  const gap = (a: number[], b: number[]) => Math.max(1e-4, Math.sqrt(Math.hypot(b[0]! - a[0]!, b[1]! - a[1]!, b[2]! - a[2]!)));
  const t1 = gap(p0, p1);
  const t2 = t1 + gap(p1, p2);
  const t3 = t2 + gap(p2, p3);
  const t = t1 + (t2 - t1) * u;
  const mix = (a: number[], b: number[], ta: number, tb: number) => a.map((v, k) => ((tb - t) / (tb - ta)) * v + ((t - ta) / (tb - ta)) * b[k]!);
  const a1 = mix(p0, p1, 0, t1);
  const a2 = mix(p1, p2, t1, t2);
  const a3 = mix(p2, p3, t2, t3);
  const b1 = mix(a1, a2, 0, t2);
  const b2 = mix(a2, a3, t1, t3);
  return mix(b1, b2, t1, t2);
}

type Layer = ReturnType<typeof layerOf>;

// A ball has at least two stacks, or it would have no body.
const ballStacks = (segments: number) => Math.max(2, Math.floor(segments / 2));

export function trianglesEach(shape: string, segments: number): number {
  switch (shape) {
    case "box": return 12;
    case "frame": return 144;
    case "cylinder": return 4 * segments;
    case "cone": return 2 * segments;
    case "ball": return 2 * segments * ballStacks(segments);
    case "crystal": return 8;
    case "ring": return 8 * segments;
    case "card": return 2;
    case "blade": return 1;
    case "tree": return 48;
    default: return 0;
  }
}

// One geometry layer: a shape, copied by a layout (docs/rooms-plan.md 1.7).
function layerOf(item: Fields, at: string, notes: Notes) {
  section(item, at, ["name", "shape", "size", "segments", "thickness", "color", "color2", "shading", "blend", "layout", "jitter", "mirror", "motion", "mesh", "tube", "terrain", "pattern"], notes);
  // How the whole layer moves or dims (docs/rooms-plan.md 1.8).
  const motion = list(item.motion, `${at}.motion`, 2, notes, (m, mAt) => {
    section(m, mAt, ["type", "axis", "speed", "amount", "phase"], notes);
    const type = choice(m, "type", mAt, ["drift", "rotate", "pulse", "flicker"], "", notes);
    if (m.type === undefined) notes.errors.push(`${mAt}.type is missing: drift, rotate, pulse or flicker`);
    const limits: Record<string, [number, number, number]> = { drift: [0.2, 0.5, 20], rotate: [6, 0, 0], pulse: [1, 0, 0.5], flicker: [3, 0, 0.35], "": [0, 0, 0] };
    const [fastest, least, most] = limits[type]!;
    const axis = point(m.axis, `${mAt}.axis`, -1, 1, [0, 1, 0], notes);
    if ((type === "drift" || type === "rotate") && Math.hypot(...axis) < 0.001) notes.errors.push(`${mAt}.axis has no direction`);
    return {
      type,
      axis,
      speed: number(m, "speed", mAt, 0, fastest, 0, notes),
      amount: type === "rotate" ? 0 : number(m, "amount", mAt, least, most, least, notes),
      phase: number(m, "phase", mAt, 0, 1, 0, notes),
    };
  });
  if (typeof item.name !== "string" || item.name.length < 1 || item.name.length > 32) notes.errors.push(`${at}.name must be text of 1 to 32 characters`);
  if (typeof item.shape !== "string" || !SHAPES.includes(item.shape)) notes.errors.push(`${at}.shape must be one of: ${SHAPES.join(", ")}`);
  const shape = typeof item.shape === "string" ? item.shape : "";
  const l = section(item.layout, `${at}.layout`, ["type", "center", "count", "spacing", "number", "radius", "innerRadius", "bearingDeg", "arcDeg", "faceCenter"], notes);
  const j = section(item.jitter, `${at}.jitter`, ["position", "yawDeg", "tiltDeg", "scaleMin", "scaleMax"], notes);
  const m = section(item.mirror, `${at}.mirror`, ["axes", "at", "dim"], notes);
  if (l.faceCenter !== undefined && typeof l.faceCenter !== "boolean") notes.errors.push(`${at}.layout.faceCenter must be true or false`);
  let axes = "";
  if (m.axes !== undefined) {
    if (typeof m.axes !== "string" || !/^[xyz]{0,3}$/.test(m.axes) || new Set(m.axes).size !== m.axes.length) {
      notes.errors.push(`${at}.mirror.axes must be made of x, y and z, each at most once`);
    } else axes = m.axes;
  }
  const colour1 = colour(item.color, `${at}.color`, 0, 1, [0.2, 0.2, 0.22], notes);
  const radius = number(l, "radius", `${at}.layout`, 3, 60, 8, notes);
  // A terrain may be wider than other shapes: it is the land itself.
  let size = point(item.size, `${at}.size`, 0.01, shape === "terrain" ? TERRAIN_WIDEST : 40, shape === "terrain" ? [60, 6, 60] : [1, 1, 1], notes);
  if (size[1]! > 40) {
    notes.warnings.push(`${at}.size has ${size[1]} for its height, outside 0.01 to 40; using 40`);
    size = [size[0]!, 40, size[2]!];
  }

  // Shapes given as data. Each section is read only for its own shape.
  const ms = section(item.mesh, `${at}.mesh`, ["vertices", "triangles", "colors", "smooth"], notes);
  const tb = section(item.tube, `${at}.tube`, ["path", "radius", "width", "ribbon", "steps", "closed", "taper"], notes);
  const tr = section(item.terrain, `${at}.terrain`, ["resolution", "octaves", "scale", "ridges", "terraces", "bowl", "colors", "cliffColor"], notes);
  const pt = section(item.pattern, `${at}.pattern`, ["type", "scale", "color", "color2", "axis"], notes);
  for (const [key, o] of [["smooth", ms], ["ribbon", tb], ["closed", tb]] as const) {
    if (o[key] !== undefined && typeof o[key] !== "boolean") notes.errors.push(`${at}.${o === ms ? "mesh" : "tube"}.${key} must be true or false`);
  }
  const mesh = { vertices: [] as number[], triangles: [] as number[], colors: [] as number[], smooth: ms.smooth === true };
  if (shape === "mesh") {
    if (item.mesh === undefined || ms.vertices === undefined || ms.triangles === undefined) notes.errors.push(`${at}.mesh is missing: { "vertices": [x, y, z, ...], "triangles": [a, b, c, ...] }`);
    mesh.vertices = numbers(ms.vertices, `${at}.mesh.vertices`, 3, 3, MESH_MOST_VERTICES, -MESH_REACH, MESH_REACH, false, "vertices", notes);
    const count = mesh.vertices.length / 3;
    mesh.triangles = numbers(ms.triangles, `${at}.mesh.triangles`, 3, 1, MESH_MOST_TRIANGLES, 0, Math.max(0, count - 1), true, "triangles", notes);
    if (count === 0) mesh.triangles = [];
    if (ms.colors !== undefined && !(Array.isArray(ms.colors) && ms.colors.length === 0)) {
      mesh.colors = numbers(ms.colors, `${at}.mesh.colors`, 3, 0, MESH_MOST_VERTICES, 0, 1, false, "colours", notes);
      if (mesh.colors.length > 0 && mesh.colors.length !== mesh.vertices.length) {
        notes.errors.push(`${at}.mesh.colors has ${mesh.colors.length / 3} colours for ${count} vertices; give one [r, g, b] for each vertex, or leave it out`);
        mesh.colors = [];
      }
    }
  }
  const tube = {
    path: [] as number[],
    radius: number(tb, "radius", `${at}.tube`, 0.005, 5, 0.1, notes),
    width: number(tb, "width", `${at}.tube`, 0.01, 20, 1, notes),
    ribbon: tb.ribbon === true,
    steps: number(tb, "steps", `${at}.tube`, 1, 16, 6, notes, true),
    closed: tb.closed === true,
    taper: number(tb, "taper", `${at}.tube`, 0, 1, 0, notes),
  };
  if (shape === "tube") {
    if (tb.path === undefined) notes.errors.push(`${at}.tube.path is missing: [x, y, z, x, y, z, ...], 2 to ${TUBE_MOST_POINTS} points`);
    tube.path = numbers(tb.path, `${at}.tube.path`, 3, tube.closed ? 3 : 2, TUBE_MOST_POINTS, -REACH, REACH, false, "points", notes);
  }
  const terrainColours = list(tr.colors, `${at}.terrain.colors`, 6, notes, (s, sAt) => {
    section(s, sAt, ["at", "color"], notes);
    if (s.color === undefined) notes.errors.push(`${sAt}.color is missing`);
    return { at: number(s, "at", sAt, 0, 1, 0, notes), color: colour(s.color, `${sAt}.color`, 0, 1, [0, 0, 0], notes) };
  });
  rising(terrainColours, `${at}.terrain.colors`, notes);
  const terrain = {
    resolution: number(tr, "resolution", `${at}.terrain`, 8, TERRAIN_MOST_RESOLUTION, 32, notes, true),
    octaves: number(tr, "octaves", `${at}.terrain`, 1, 6, 4, notes, true),
    scale: number(tr, "scale", `${at}.terrain`, 2, 100, 20, notes),
    ridges: number(tr, "ridges", `${at}.terrain`, 0, 1, 0, notes),
    terraces: number(tr, "terraces", `${at}.terrain`, 0, 16, 0, notes, true),
    bowl: number(tr, "bowl", `${at}.terrain`, 0, 1, 0, notes),
    colors: terrainColours,
    cliffColor: optionalColour(tr.cliffColor, `${at}.terrain.cliffColor`, notes),
  };
  if (shape === "terrain" && motion.some((m) => m.type === "drift" || m.type === "rotate")) notes.errors.push(`${at}.motion: a terrain cannot drift or rotate (it is the land around the user); pulse and flicker are fine`);
  const pattern = {
    type: choice(pt, "type", `${at}.pattern`, PATTERNS, "none", notes),
    scale: number(pt, "scale", `${at}.pattern`, 0.05, 40, 1, notes),
    color: optionalColour(pt.color, `${at}.pattern.color`, notes),
    color2: optionalColour(pt.color2, `${at}.pattern.color2`, notes),
    axis: choice(pt, "axis", `${at}.pattern`, ["x", "y", "z"], "y", notes),
  };
  return {
    name: typeof item.name === "string" ? item.name : "",
    shape,
    size,
    segments: number(item, "segments", at, 3, shape === "ring" ? 64 : 16, 8, notes, true),
    thickness: number(item, "thickness", at, 0.005, 1, 0.05, notes),
    color: colour1,
    color2: colour(item.color2, `${at}.color2`, 0, 1, colour1, notes),
    shading: choice(item, "shading", at, ["flat", "shaded", "lit"], "shaded", notes),
    blend: choice(item, "blend", at, ["solid", "add"], "solid", notes),
    layout: {
      type: choice(l, "type", `${at}.layout`, ["single", "grid", "ring", "scatter"], "single", notes),
      center: point(l.center, `${at}.layout.center`, -60, 60, [0, 0, 0], notes),
      count: point(l.count, `${at}.layout.count`, 1, 40, [1, 1, 1], notes, true),
      spacing: point(l.spacing, `${at}.layout.spacing`, 0.1, 30, [2, 2, 2], notes),
      number: number(l, "number", `${at}.layout`, 1, 2000, 12, notes, true),
      radius,
      innerRadius: number(l, "innerRadius", `${at}.layout`, 0, radius, 0, notes),
      bearingDeg: number(l, "bearingDeg", `${at}.layout`, -180, 180, 0, notes),
      arcDeg: number(l, "arcDeg", `${at}.layout`, 10, 360, 360, notes),
      faceCenter: l.faceCenter !== false,
    },
    jitter: {
      position: point(j.position, `${at}.jitter.position`, 0, 5, [0, 0, 0], notes),
      yawDeg: number(j, "yawDeg", `${at}.jitter`, 0, 180, 0, notes),
      tiltDeg: number(j, "tiltDeg", `${at}.jitter`, 0, 30, 0, notes),
      scaleMin: number(j, "scaleMin", `${at}.jitter`, 0.25, 4, 1, notes),
      scaleMax: number(j, "scaleMax", `${at}.jitter`, 0.25, 4, 1, notes),
    },
    mirror: {
      axes,
      at: point(m.at, `${at}.mirror.at`, -30, 30, [0, 0, 0], notes),
      dim: number(m, "dim", `${at}.mirror`, 0, 1, 0.6, notes),
    },
    motion,
    mesh,
    tube,
    terrain,
    pattern,
  };
}

// Triangles in one copy of a layer.
export function shapeTriangles(layer: Pick<Layer, "shape" | "segments" | "mesh" | "tube" | "terrain">): number {
  switch (layer.shape) {
    case "mesh":
      return layer.mesh.triangles.length / 3;
    case "tube": {
      const n = layer.tube.path.length / 3;
      if (n < 2) return 0;
      const quads = (layer.tube.closed ? n : n - 1) * layer.tube.steps;
      return layer.tube.ribbon ? 2 * quads : 2 * layer.segments * quads + (layer.tube.closed ? 0 : 2 * layer.segments);
    }
    case "terrain": {
      const r = layer.terrain.resolution;
      return 4 * r * (2 * r - 1);
    }
    default:
      return trianglesEach(layer.shape, layer.segments);
  }
}

// Half the size of one copy along each axis, about its own centre: for the
// named shapes half of `size`; for the shapes given as data, from the data.
export function layerExtent(layer: Pick<Layer, "shape" | "size" | "mesh" | "tube">): number[] {
  const { size } = layer;
  const furthest = (points: number[][]) => [0, 1, 2].map((k) => points.reduce((most, p) => Math.max(most, Math.abs(p[k]!)), 0));
  if (layer.shape === "mesh") {
    const points: number[][] = [];
    for (let i = 0; i < layer.mesh.vertices.length; i += 3) points.push(layer.mesh.vertices.slice(i, i + 3));
    return furthest(points).map((v, k) => v * size[k]!);
  }
  if (layer.shape === "tube") {
    const thick = layer.tube.ribbon ? layer.tube.width / 2 : layer.tube.radius;
    return furthest(tubeCurve(layer.tube.path, layer.tube.closed, layer.tube.steps)).map((v, k) => v * size[k]! + thick);
  }
  if (layer.shape === "terrain") return [size[0]! / 2, size[1]!, size[2]! / 2];
  return size.map((v) => v / 2);
}

// One emitter of particles (docs/rooms-plan.md 1.9).
function emitterOf(item: Fields, at: string, notes: Notes) {
  section(item, at, ["kind", "count", "color", "size", "region", "velocity", "wander", "lifeMin", "lifeMax", "twinkle"], notes);
  if (item.kind === undefined) notes.errors.push(`${at}.kind is missing: ember, firefly, snow or dust`);
  const kind = choice(item, "kind", at, Object.keys(KINDS), "dust", notes);
  const like = KINDS[kind]!;
  const r = section(item.region, `${at}.region`, ["shape", "center", "size", "radius", "thickness"], notes);
  const lifeMin = number(item, "lifeMin", at, 1, 30, 4, notes);
  return {
    kind,
    count: number(item, "count", at, 0, 800, 100, notes, true),
    color: colour(item.color, `${at}.color`, 0, 1, like.color, notes),
    size: number(item, "size", at, 0.005, 0.15, 0.03, notes),
    region: {
      shape: choice(r, "shape", `${at}.region`, ["box", "ring", "disc"], "box", notes),
      center: point(r.center, `${at}.region.center`, -30, 30, [0, 2, 0], notes),
      size: point(r.size, `${at}.region.size`, 0.5, 40, [10, 4, 10], notes),
      radius: number(r, "radius", `${at}.region`, 1, 30, 8, notes),
      thickness: number(r, "thickness", `${at}.region`, 0.1, 5, 1, notes),
    },
    velocity: point(item.velocity, `${at}.velocity`, -1, 1, like.velocity, notes),
    wander: number(item, "wander", at, 0, 0.5, like.wander, notes),
    lifeMin,
    lifeMax: number(item, "lifeMax", at, lifeMin, 30, Math.max(8, lifeMin), notes),
    twinkle: number(item, "twinkle", at, 0, 1, like.twinkle, notes),
  };
}

// How much of the view an emitter's glow paints.
export function emitterCover(e: ReturnType<typeof emitterOf>): number {
  const distance = Math.max(3, e.region.shape === "box" ? Math.hypot(...e.region.center) : e.region.radius);
  return (e.count * e.size * e.size) / (distance * distance);
}

const length = (v: number[]) => Math.hypot(...v);

// What a layer adds up to: copies and triangles after mirroring, how much of
// the view its glow covers, and the furthest any copy can be from the centre.
export function layerCost(layer: Layer): { copies: number; triangles: number; draws: number; glow: number; far: number } {
  const { layout, jitter } = layer;
  const plain = layout.type === "grid" ? layout.count[0]! * layout.count[1]! * layout.count[2]! : layout.type === "single" ? 1 : layout.number;
  const copies = plain * 2 ** layer.mirror.axes.length;
  const triangles = copies * shapeTriangles(layer);
  const scale = Math.max(jitter.scaleMin, jitter.scaleMax);
  const centre = layout.center;
  const ringLike = layout.type === "ring" || layout.type === "scatter";
  const distance = Math.max(3, ringLike ? layout.radius : length(centre));
  // The named shapes fill `size`; the others are measured from their data.
  const extent = layerExtent(layer);
  const size = SHAPES.indexOf(layer.shape) < 10 ? layer.size : extent.map((v) => 2 * v);
  const glow = layer.blend === "add" ? (copies * Math.max(size[0]!, size[2]!) * scale * size[1]! * scale) / (distance * distance) : 0;
  // A terrain is a disc, not a box: its furthest point is on its rim.
  const reach = layer.shape === "terrain" ? Math.hypot(Math.max(extent[0]!, extent[2]!), extent[1]!) : length(extent);
  const half = reach * scale + length(jitter.position);
  let far: number;
  if (layout.type === "grid") {
    const extent = [0, 1, 2].map((i) => ((layout.count[i]! - 1) * layout.spacing[i]!) / 2);
    far = length([0, 1, 2].map((i) => Math.abs(centre[i]!) + extent[i]!));
  } else if (layout.type === "single") far = length(centre);
  else far = Math.hypot(Math.hypot(centre[0]!, centre[2]!) + layout.radius, Math.abs(centre[1]!) + size[1]!);
  return { copies, triangles, draws: triangles > SPLIT_ABOVE ? 4 : 1, glow, far: far + half };
}

export function validId(id: unknown): id is string {
  return typeof id === "string" && /^[a-z0-9-]{1,32}$/.test(id);
}

// Checks a recipe that has already been parsed from JSON.
export function checkRoom(value: unknown): RoomCheck {
  const notes: Notes = { errors: [], warnings: [] };
  const fail = (): RoomCheck => ({ ok: false, errors: notes.errors, warnings: notes.warnings, cost: 0, recipe: null });
  if (!isObject(value)) {
    notes.errors.push("the recipe must be one JSON object: { ... }");
    return fail();
  }
  const top = section(value, "", ["format", "id", "name", "description", "seed", "background", "keepClear", "grade", "arrive", "platform", "sky", "ground", "haze", "geometry", "lights", "particles", "sound", ...NOT_YET], notes);
  if (top.format !== FORMAT) notes.errors.push(`format must be ${FORMAT}`);
  if (!validId(top.id)) notes.errors.push("id must be 1 to 32 characters of a-z, 0-9 and -");
  for (const key of NOT_YET) {
    if (top[key] !== undefined) notes.errors.push(`${key}: this version of Nthplace cannot build it yet; leave it out`);
  }

  const g = section(top.grade, "grade", ["exposure", "saturation", "tint"], notes);
  const arrive = section(top.arrive, "arrive", ["type", "seconds"], notes);
  const s = section(top.sky, "sky", ["gradient", "turnDegPerSecond", "glow", "clouds", "stars", "band", "bright", "shooting", "nebula", "sun", "planets"], notes);
  // The painted nebula, the sun, the planets and the platform (the headset's RoomVista.cs).
  const nb = section(s.nebula, "sky.nebula", ["brightness", "scale", "warp", "cover", "dust", "starDust", "colours", "bandBearingDeg", "bandTiltDeg", "bandWidthDeg", "bandBoost", "core", "calmAheadDeg", "calm"], notes);
  const core = section(nb.core, "sky.nebula.core", ["bearingDeg", "elevationDeg", "widthDeg", "strength", "color"], notes);
  const skySun = section(s.sun, "sky.sun", ["bearingDeg", "elevationDeg", "sizeDeg", "glare", "color"], notes);
  const pf = section(top.platform, "platform", ["radius", "reflect", "blur", "spacing", "lineWidth", "color", "lineColor"], notes);
  const hues = list(nb.colours, "sky.nebula.colours", 4, notes, (item, at) => {
    const o = section(item, at, ["color"], notes);
    return { color: colour(o.color, `${at}.color`, 0, 1, [0.2, 0.34, 1], notes) };
  });
  const planets = list(s.planets, "sky.planets", 2, notes, (item, at) => {
    const o = section(item, at, ["kind", "bearingDeg", "elevationDeg", "sizeDeg", "tiltDeg", "rollDeg", "bands", "spinDegPerSecond", "color", "color2", "color3", "atmosphere", "rings"], notes);
    const rg = section(o.rings, `${at}.rings`, ["inner", "outer", "opacity", "color"], notes);
    const rings = {
      inner: number(rg, "inner", `${at}.rings`, 1.05, 3.4, 1.35, notes),
      outer: number(rg, "outer", `${at}.rings`, 0, 3.5, 0, notes),
      opacity: number(rg, "opacity", `${at}.rings`, 0, 1, 0.8, notes),
      color: colour(rg.color, `${at}.rings.color`, 0, 1, [0.8, 0.72, 0.6], notes),
    };
    if (rings.outer > 0 && rings.outer < rings.inner + 0.1) notes.errors.push(`${at}.rings.outer must be at least 0.1 more than rings.inner`);
    return {
      kind: choice(o, "kind", at, ["gas", "rock"], "gas", notes),
      bearingDeg: number(o, "bearingDeg", at, -360, 360, 0, notes),
      elevationDeg: number(o, "elevationDeg", at, -90, 90, 20, notes),
      sizeDeg: number(o, "sizeDeg", at, 1, 45, 12, notes),
      tiltDeg: number(o, "tiltDeg", at, -90, 90, 18, notes),
      rollDeg: number(o, "rollDeg", at, -90, 90, 12, notes),
      bands: number(o, "bands", at, 2, 24, 9, notes),
      spinDegPerSecond: number(o, "spinDegPerSecond", at, 0, 3, 0.4, notes),
      color: colour(o.color, `${at}.color`, 0, 1, [0.78, 0.62, 0.44], notes),
      color2: colour(o.color2, `${at}.color2`, 0, 1, [0.5, 0.36, 0.28], notes),
      color3: colour(o.color3, `${at}.color3`, 0, 1, [0.9, 0.84, 0.74], notes),
      atmosphere: colour(o.atmosphere, `${at}.atmosphere`, 0, 1, [0.35, 0.55, 1], notes),
      rings,
    };
  });
  const glow = section(s.glow, "sky.glow", ["color", "heightDeg"], notes);
  const c = section(s.clouds, "sky.clouds", ["brightness", "detail", "octaves", "starts", "full", "colourDetail", "colours", "bandBoost", "thinning", "bandWidthDeg"], notes);
  const st = section(s.stars, "sky.stars", ["count", "sizeMin", "sizeMax", "levelMin", "levelMax", "sizeFollowsBrightness", "tints"], notes);
  const b = section(s.band, "sky.band", ["count", "sizeMin", "sizeMax", "levelMin", "levelMax", "bearingDeg", "tiltDeg", "spreadDeg", "wideShare", "wideFactor"], notes);
  const br = section(s.bright, "sky.bright", ["count", "apartDeg", "scaleMin", "scaleMax", "levelMin", "levelMax"], notes);
  const sh = section(s.shooting, "sky.shooting", ["enabled", "waitMin", "waitMax", "seconds", "lengthDeg", "travelDeg", "width", "level", "clearAheadDeg"], notes);

  const gr = section(top.ground, "ground", ["type", "radius", "color", "edgeColor", "patchiness", "lineColor", "spacing", "lineWidth"], notes);
  const hz = section(top.haze, "haze", ["color", "start", "end", "amount"], notes);
  const li = section(top.lights, "lights", ["ambient", "sun", "points"], notes);
  const sun = section(li.sun, "lights.sun", ["color", "intensity", "bearingDeg", "elevationDeg"], notes);
  const points = list(li.points, "lights.points", MOST_POINTS, notes, (item, at) => {
    section(item, at, ["position", "color", "intensity", "range", "flicker", "speed"], notes);
    if (item.position === undefined) notes.errors.push(`${at}.position is missing: [x, y, z]`);
    return {
      position: point(item.position, `${at}.position`, -30, 30, [0, 0, 0], notes),
      color: colour(item.color, `${at}.color`, 0, 1, [1, 1, 1], notes),
      intensity: number(item, "intensity", at, 0, 3, 1, notes),
      range: number(item, "range", at, 0.5, 15, 6, notes),
      flicker: number(item, "flicker", at, 0, 0.35, 0, notes),
      speed: number(item, "speed", at, 0, 3, 2, notes),
    };
  });
  const particles = list(top.particles, "particles", 6, notes, (item, at) => emitterOf(item, at, notes));
  const sound = list(top.sound, "sound", 2, notes, (item, at) => {
    section(item, at, ["bed", "volume"], notes);
    if (item.bed === undefined) notes.errors.push(`${at}.bed is missing: one of ${BEDS.join(", ")}`);
    return { bed: choice(item, "bed", at, BEDS, "wind", notes), volume: number(item, "volume", at, 0, 0.5, 0.25, notes) };
  });
  const background = colour(top.background, "background", 0, 0.2, [0.012, 0.014, 0.022], notes);
  const hazeStart = number(hz, "start", "haze", 3, 60, 20, notes);
  const geometry = list(top.geometry, "geometry", 16, notes, (item, at) => layerOf(item, at, notes));
  const layerNames = new Set<string>();
  geometry.forEach((layer, i) => {
    if (layer.name && layerNames.has(layer.name)) notes.errors.push(`geometry[${i}].name: another layer is already named ${layer.name}`);
    layerNames.add(layer.name);
  });

  const stop = (low: number, high: number) => (item: Fields, at: string) => {
    section(item, at, ["at", "color"], notes);
    if (item.at === undefined) notes.errors.push(`${at}.at is missing`);
    if (item.color === undefined) notes.errors.push(`${at}.color is missing`);
    return { at: number(item, "at", at, low, high, 0, notes), color: colour(item.color, `${at}.color`, 0, 1, [0, 0, 0], notes) };
  };

  const gradient = list(s.gradient, "sky.gradient", 8, notes, stop(-90, 90));
  rising(gradient, "sky.gradient", notes);

  const cloudStarts = number(c, "starts", "sky.clouds", -0.5, 0.5, 0, notes);
  let colours = list(c.colours, "sky.clouds.colours", 6, notes, stop(-1, 1));
  rising(colours, "sky.clouds.colours", notes);
  if (colours.length === 0) colours = [{ at: 0, color: [0.2, 0.34, 1] }];

  let tints = list(st.tints, "sky.stars.tints", 3, notes, (item, at) => {
    section(item, at, ["color", "share"], notes);
    return { color: colour(item.color, `${at}.color`, 0, 1, [1, 1, 1], notes), share: number(item, "share", at, 0, 1, 0, notes) };
  });
  if (tints.length === 0) tints = [{ color: [1, 1, 1], share: 1 }];
  if (tints.slice(1).reduce((sum, t) => sum + t.share, 0) > 1) {
    notes.errors.push("sky.stars.tints: the shares after the first add up to more than 1 (the first tint takes what the others leave)");
  }

  if (sh.enabled !== undefined && typeof sh.enabled !== "boolean") notes.errors.push("sky.shooting.enabled must be true or false");
  const waitMin = number(sh, "waitMin", "sky.shooting", 10, 600, 40, notes);

  const recipe = {
    format: FORMAT,
    id: validId(top.id) ? top.id : "",
    name: text(top, "name", 1, 40, null, notes),
    description: text(top, "description", 0, 200, "", notes),
    seed: number(top, "seed", "", 0, 1_000_000, 4477, notes, true),
    background,
    keepClear: number(top, "keepClear", "", 3, 10, 3.5, notes),
    platform: {
      radius: number(pf, "radius", "platform", 0, 40, 0, notes),
      reflect: number(pf, "reflect", "platform", 0, 1, 0.6, notes),
      blur: number(pf, "blur", "platform", 0, 6, 2, notes),
      spacing: number(pf, "spacing", "platform", 0.25, 5, 1, notes),
      lineWidth: number(pf, "lineWidth", "platform", 0.004, 0.1, 0.012, notes),
      color: colour(pf.color, "platform.color", 0, 0.35, [0.02, 0.024, 0.034], notes),
      lineColor: colour(pf.lineColor, "platform.lineColor", 0, 0.5, [0.1, 0.13, 0.2], notes),
    },
    arrive: {
      type: choice(arrive, "type", "arrive", ["none", "fade", "grow", "rise"], "none", notes),
      seconds: number(arrive, "seconds", "arrive", 0.5, 8, 3, notes),
    },
    grade: {
      exposure: number(g, "exposure", "grade", 0.5, 1.5, 1, notes),
      saturation: number(g, "saturation", "grade", 0, 1.5, 1, notes),
      tint: colour(g.tint, "grade.tint", 0.5, 1, [1, 1, 1], notes),
    },
    ground: {
      type: choice(gr, "type", "ground", ["none", "disc", "grid"], "none", notes),
      radius: number(gr, "radius", "ground", 5, 60, 30, notes),
      color: colour(gr.color, "ground.color", 0, 0.35, [0.03, 0.03, 0.035], notes),
      edgeColor: colour(gr.edgeColor, "ground.edgeColor", 0, 0.35, background, notes),
      patchiness: number(gr, "patchiness", "ground", 0, 1, 0, notes),
      lineColor: colour(gr.lineColor, "ground.lineColor", 0, 0.5, [0.1, 0.12, 0.16], notes),
      spacing: number(gr, "spacing", "ground", 0.5, 5, 1, notes),
      lineWidth: number(gr, "lineWidth", "ground", 0.01, 0.1, 0.02, notes),
    },
    haze: {
      color: colour(hz.color, "haze.color", 0, 0.35, background, notes),
      start: hazeStart,
      end: number(hz, "end", "haze", hazeStart + 1, 70, Math.max(60, hazeStart + 1), notes),
      amount: number(hz, "amount", "haze", 0, 1, 0, notes),
    },
    geometry,
    lights: {
      ambient: colour(li.ambient, "lights.ambient", 0, 1, [0.22, 0.22, 0.25], notes),
      sun: {
        color: colour(sun.color, "lights.sun.color", 0, 1, [0.9, 0.93, 1], notes),
        intensity: number(sun, "intensity", "lights.sun", 0, 1.5, 0.9, notes),
        bearingDeg: number(sun, "bearingDeg", "lights.sun", -180, 180, 150, notes),
        elevationDeg: number(sun, "elevationDeg", "lights.sun", -10, 90, 50, notes),
      },
      points,
    },
    particles,
    sound,
    sky: {
      gradient,
      turnDegPerSecond: number(s, "turnDegPerSecond", "sky", 0, 1, 0, notes),
      nebula: {
        brightness: number(nb, "brightness", "sky.nebula", 0, 1.5, 0, notes),
        scale: number(nb, "scale", "sky.nebula", 0.5, 4, 1.6, notes),
        warp: number(nb, "warp", "sky.nebula", 0, 2, 0.8, notes),
        cover: number(nb, "cover", "sky.nebula", 0, 1, 0.35, notes),
        dust: number(nb, "dust", "sky.nebula", 0, 1, 0.6, notes),
        starDust: number(nb, "starDust", "sky.nebula", 0, 1, 0.5, notes),
        colours: hues,
        bandBearingDeg: number(nb, "bandBearingDeg", "sky.nebula", -360, 360, 0, notes),
        bandTiltDeg: number(nb, "bandTiltDeg", "sky.nebula", 0, 90, 55, notes),
        bandWidthDeg: number(nb, "bandWidthDeg", "sky.nebula", 4, 60, 22, notes),
        bandBoost: number(nb, "bandBoost", "sky.nebula", 0, 1, 0.45, notes),
        core: {
          bearingDeg: number(core, "bearingDeg", "sky.nebula.core", -360, 360, 150, notes),
          elevationDeg: number(core, "elevationDeg", "sky.nebula.core", -90, 90, 20, notes),
          widthDeg: number(core, "widthDeg", "sky.nebula.core", 3, 80, 22, notes),
          strength: number(core, "strength", "sky.nebula.core", 0, 1.5, 0, notes),
          color: colour(core.color, "sky.nebula.core.color", 0, 1, [1, 0.72, 0.5], notes),
        },
        calmAheadDeg: number(nb, "calmAheadDeg", "sky.nebula", 20, 80, 40, notes),
        calm: number(nb, "calm", "sky.nebula", 0, 1, 0.6, notes),
      },
      sun: {
        bearingDeg: number(skySun, "bearingDeg", "sky.sun", -360, 360, 140, notes),
        elevationDeg: number(skySun, "elevationDeg", "sky.sun", -90, 90, 25, notes),
        sizeDeg: number(skySun, "sizeDeg", "sky.sun", 0, 30, 0, notes),
        glare: number(skySun, "glare", "sky.sun", 0, 1, 0.6, notes),
        color: colour(skySun.color, "sky.sun.color", 0, 1, [1, 0.93, 0.82], notes),
      },
      planets,
      glow: {
        color: colour(glow.color, "sky.glow.color", 0, 1, [0.034, 0.045, 0.072], notes),
        heightDeg: number(glow, "heightDeg", "sky.glow", 0, 45, 0, notes),
      },
      clouds: {
        brightness: number(c, "brightness", "sky.clouds", 0, 0.3, 0, notes),
        detail: number(c, "detail", "sky.clouds", 0.5, 5, 1.8, notes),
        octaves: number(c, "octaves", "sky.clouds", 1, 5, 5, notes, true),
        starts: cloudStarts,
        full: number(c, "full", "sky.clouds", Math.round((cloudStarts + 0.05) * 1000) / 1000, 0.8, Math.max(0.32, cloudStarts + 0.05), notes),
        colourDetail: number(c, "colourDetail", "sky.clouds", 0.3, 4, 1.1, notes),
        colours,
        bandBoost: number(c, "bandBoost", "sky.clouds", 0, 0.4, 0, notes),
        thinning: number(c, "thinning", "sky.clouds", 0, 0.2, 0, notes),
        bandWidthDeg: number(c, "bandWidthDeg", "sky.clouds", 4, 60, 18, notes),
      },
      stars: {
        count: number(st, "count", "sky.stars", 0, 6000, 0, notes, true),
        sizeMin: number(st, "sizeMin", "sky.stars", 0.04, 0.3, 0.08, notes),
        sizeMax: number(st, "sizeMax", "sky.stars", 0.04, 0.3, 0.18, notes),
        levelMin: number(st, "levelMin", "sky.stars", 0, STAR_CEILING, 0.13, notes),
        levelMax: number(st, "levelMax", "sky.stars", 0, STAR_CEILING, 0.45, notes),
        sizeFollowsBrightness: number(st, "sizeFollowsBrightness", "sky.stars", 0, 1, 0.6, notes),
        tints,
      },
      band: {
        count: number(b, "count", "sky.band", 0, 6000, 0, notes, true),
        sizeMin: number(b, "sizeMin", "sky.band", 0.04, 0.3, 0.065, notes),
        sizeMax: number(b, "sizeMax", "sky.band", 0.04, 0.3, 0.12, notes),
        levelMin: number(b, "levelMin", "sky.band", 0, STAR_CEILING, 0.08, notes),
        levelMax: number(b, "levelMax", "sky.band", 0, STAR_CEILING, 0.28, notes),
        bearingDeg: number(b, "bearingDeg", "sky.band", -180, 180, 0, notes),
        tiltDeg: number(b, "tiltDeg", "sky.band", 0, 90, 55, notes),
        spreadDeg: number(b, "spreadDeg", "sky.band", 1, 30, 6, notes),
        wideShare: number(b, "wideShare", "sky.band", 0, 0.5, 0.25, notes),
        wideFactor: number(b, "wideFactor", "sky.band", 1, 4, 2.2, notes),
      },
      bright: {
        count: number(br, "count", "sky.bright", 0, 24, 0, notes, true),
        apartDeg: number(br, "apartDeg", "sky.bright", 10, 60, 35, notes),
        scaleMin: number(br, "scaleMin", "sky.bright", 0.3, 2, 0.75, notes),
        scaleMax: number(br, "scaleMax", "sky.bright", 0.3, 2, 1.15, notes),
        levelMin: number(br, "levelMin", "sky.bright", 0, STAR_CEILING, 0.5, notes),
        levelMax: number(br, "levelMax", "sky.bright", 0, STAR_CEILING, 0.66, notes),
      },
      shooting: {
        enabled: sh.enabled === true,
        waitMin,
        waitMax: number(sh, "waitMax", "sky.shooting", waitMin, 600, Math.max(90, waitMin), notes),
        seconds: number(sh, "seconds", "sky.shooting", 0.5, 3, 1, notes),
        lengthDeg: number(sh, "lengthDeg", "sky.shooting", 1, 15, 6, notes),
        travelDeg: number(sh, "travelDeg", "sky.shooting", 2, 40, 14, notes),
        width: number(sh, "width", "sky.shooting", 0.05, 0.3, 0.14, notes),
        level: number(sh, "level", "sky.shooting", 0, STAR_CEILING, 0.62, notes),
        clearAheadDeg: number(sh, "clearAheadDeg", "sky.shooting", 30, 150, 60, notes),
      },
    },
  };

  // Caps and the budget (docs/rooms-plan.md 1.12).
  const sky = recipe.sky;
  const starCount = sky.stars.count + sky.band.count;
  if (starCount > MOST_STARS) notes.errors.push(`sky: stars.count plus band.count is ${starCount}; the cap is ${MOST_STARS}`);
  const clouds = sky.clouds.brightness > 0;
  const base = sky.gradient.length > 0 || sky.glow.heightDeg > 0;
  let draws = (base ? 1 : 0) + (clouds ? 1 : 0) + 1 + (sky.shooting.enabled ? 1 : 0) + (recipe.ground.type === "none" ? 0 : 1) + recipe.particles.length;
  // The vista: six sides of a painted nebula, a sun, each planet and its rings, the platform.
  const painted = sky.nebula.brightness > 0;
  draws += (painted ? 6 : 0) + (sky.sun.sizeDeg > 0 ? 1 : 0) + sky.planets.reduce((sum, p) => sum + (p.rings.outer > 0 ? 2 : 1), 0) + (recipe.platform.radius > 0 ? 1 : 0);
  let triangles = 0;
  let lit = 0;
  let copies = 0;
  let glowCover = 0;
  recipe.geometry.forEach((layer, i) => {
    const cost = layerCost(layer);
    triangles += cost.triangles;
    if (layer.shading === "lit") lit += cost.triangles;
    copies += cost.copies;
    draws += cost.draws;
    glowCover += cost.glow;
    if (cost.far > REACH) notes.errors.push(`geometry[${i}] (${layer.name}): a copy would be ${Math.ceil(cost.far)} m from the centre; the furthest allowed is ${REACH}`);
  });
  if (triangles > MOST_TRIANGLES) notes.errors.push(`geometry: ${triangles} triangles in total is over the cap of ${MOST_TRIANGLES}`);
  if (lit > MOST_LIT_TRIANGLES) notes.errors.push(`geometry: ${lit} triangles with "lit" shading is over the cap of ${MOST_LIT_TRIANGLES}; use "shaded" for the layers far from the point lights`);
  const specks = recipe.particles.reduce((sum, e) => sum + e.count, 0);
  const speckCover = recipe.particles.reduce((sum, e) => sum + emitterCover(e), 0);
  if (specks > MOST_PARTICLES) notes.errors.push(`particles: ${specks} in total is over the cap of ${MOST_PARTICLES}`);
  if (speckCover > MOST_PARTICLE_COVER) notes.errors.push(`particles: they cover ${speckCover.toFixed(3)} of the view; the cap is ${MOST_PARTICLE_COVER}. Use fewer, smaller or further ones`);
  if (copies > MOST_COPIES) notes.errors.push(`geometry: ${copies} shape copies in total is over the cap of ${MOST_COPIES}`);
  if (glowCover > MOST_GLOW) notes.errors.push(`geometry: the glowing layers (blend "add") cover ${glowCover.toFixed(1)} of the view; the cap is ${MOST_GLOW}. Use fewer, smaller or further ones`);
  if (draws > MOST_DRAW_CALLS) notes.errors.push(`the room needs ${draws} draw calls; the cap is ${MOST_DRAW_CALLS}`);
  const cost = Math.round((clouds ? 5 : 0) + (painted ? 5 : 0) + 2 * sky.planets.length + starCount / 1000 + draws + triangles / 2000 + lit / 1000 + specks / 50 + 8 * recipe.lights.points.length);
  if (cost > BUDGET) notes.errors.push(`the room costs ${cost} points; the budget is ${BUDGET}`);

  if (notes.errors.length > 0) return fail();
  return { ok: true, errors: [], warnings: notes.warnings, cost, recipe };
}

// Checks the text of a recipe file.
export function checkRoomText(textOfFile: string): RoomCheck {
  if (Buffer.byteLength(textOfFile, "utf8") > MAX_BYTES) {
    return { ok: false, errors: [`the file is larger than ${MAX_BYTES / 1024} KB`], warnings: [], cost: 0, recipe: null };
  }
  let value: unknown;
  try {
    value = JSON.parse(textOfFile);
  } catch (e) {
    return { ok: false, errors: [`the file is not valid JSON: ${e instanceof Error ? e.message : e}`], warnings: [], cost: 0, recipe: null };
  }
  return checkRoom(value);
}

// Reads a recipe file: only a regular file (never a link), and not a large one.
// `parsed` is false when the text was not JSON at all, which a file that is
// still being written also looks like.
export function readRoomFile(path: string): RoomCheck & { parsed: boolean; missing: boolean } {
  const bad = (error: string, missing = false) => ({ ok: false, errors: [error], warnings: [], cost: 0, recipe: null, parsed: true, missing });
  let info;
  try {
    info = lstatSync(path);
  } catch {
    return bad("there is no such file", true);
  }
  if (!info.isFile()) return bad("it is not a regular file");
  if (info.size > MAX_BYTES) return bad(`the file is larger than ${MAX_BYTES / 1024} KB`);
  let content: string;
  try {
    content = readFileSync(path, "utf8");
  } catch (e) {
    return bad(`the file could not be read: ${e instanceof Error ? e.message : e}`);
  }
  if (content.trim() === "") return { ...bad("the file is empty"), parsed: false };
  const check = checkRoomText(content);
  const parsed = !(check.errors.length === 1 && check.errors[0]!.startsWith("the file is not valid JSON"));
  return { ...check, parsed, missing: false };
}

// ---- the library ----

export type RoomEntry = { id: string; name: string; description: string; source: "builtin" | "kept"; ok: boolean; problem: string; cost: number };

const BUILTIN_DIR = fileURLToPath(new URL("../rooms", import.meta.url));
export const KEPT_DIR = join(DIR, "rooms");
// Where a room is drafted until the designer agent has its own folder.
export const STUDIO_DIR = join(DIR, "rooms-studio");

type Loaded = RoomEntry & { recipe: Record<string, unknown> | null; warnings: string[] };

function loadFolder(folder: string, source: "builtin" | "kept", taken: Set<string>): Loaded[] {
  let names: string[];
  try {
    names = readdirSync(folder).filter((n) => n.endsWith(".json")).sort();
  } catch {
    return [];
  }
  const found: Loaded[] = [];
  for (const name of names.slice(0, 200)) {
    const id = basename(name, ".json");
    const check = readRoomFile(join(folder, name));
    let problem = check.errors.join("; ");
    if (!validId(id)) problem = "the file's name must be 1 to 32 characters of a-z, 0-9 and -";
    else if (check.ok && check.recipe!.id !== id) problem = `the file is named ${id} but its id is ${String(check.recipe!.id)}`;
    else if (taken.has(id)) problem = "a built-in room already has this id";
    const ok = problem === "";
    found.push({
      id,
      name: ok ? String(check.recipe!.name) : id,
      description: ok ? String(check.recipe!.description) : "",
      source,
      ok,
      problem,
      cost: ok ? check.cost : 0,
      recipe: ok ? check.recipe : null,
      warnings: check.warnings,
    });
  }
  return found;
}

function library(): Loaded[] {
  const builtin = loadFolder(BUILTIN_DIR, "builtin", new Set());
  const kept = loadFolder(KEPT_DIR, "kept", new Set(builtin.map((r) => r.id)));
  return [...builtin, ...kept];
}

// ---- the draft, and who is watching ----

type Send = (message: Record<string, unknown>) => void;
// A viewer, as far as rooms are concerned: something to send to.
export type RoomViewer = { send: Send };

const SETTLE_MS = 500; // after the last change to the file
const HALF_WRITTEN_MS = 2000; // more time for a file that does not parse

let broadcastAll: Send = () => {};
let draftFile = join(STUDIO_DIR, "room.json");
let draftAgent = "";
let revision = 0;
let draft: (RoomCheck & { revision: number }) | null = null; // the last reading of the file
let lastGood: { revision: number; cost: number; warnings: string[]; recipe: Record<string, unknown> } | null = null;
let lastStatus: Record<string, unknown> | null = null;
const watchers = new Set<RoomViewer>();
let settle: NodeJS.Timeout | undefined;
let listTimer: NodeJS.Timeout | undefined;
let draftWatch: ReturnType<typeof watch> | undefined;

export function roomsMessage(): Record<string, unknown> {
  const rooms: RoomEntry[] = library().map(({ recipe: _recipe, warnings: _warnings, ...entry }) => entry);
  return {
    type: "rooms",
    rooms,
    draft: draft ? { id: "draft", agent: draftAgent, revision: draft.revision, ok: draft.ok } : null,
  };
}

function roomMessage(id: string, good: { revision: number; cost: number; warnings: string[]; recipe: Record<string, unknown> }): Record<string, unknown> {
  return { type: "room", id, revision: good.revision, cost: good.cost, warnings: good.warnings, recipe: good.recipe };
}

function problemMessage(id: string, rev: number, errors: string[]): Record<string, unknown> {
  return { type: "room_problem", id, revision: rev, errors: errors.slice(0, 20) };
}

function toWatchers(message: Record<string, unknown>): void {
  for (const viewer of watchers) viewer.send(message);
}

// Reads the draft file now. `patient` gives a file that does not parse two
// more seconds first: it may be half written.
function readDraft(patient: boolean): void {
  const check = readRoomFile(draftFile);
  if (check.missing) {
    if (draft) {
      draft = null;
      lastGood = null;
      broadcastAll(roomsMessage());
    }
    return;
  }
  if (!check.parsed && patient) {
    clearTimeout(settle);
    settle = setTimeout(() => readDraft(false), HALF_WRITTEN_MS);
    return;
  }
  revision++;
  draft = { ...check, revision };
  if (check.ok) {
    lastGood = { revision, cost: check.cost, warnings: check.warnings, recipe: check.recipe! };
    toWatchers(roomMessage("draft", lastGood));
  } else {
    toWatchers(problemMessage("draft", revision, check.errors));
  }
  broadcastAll(roomsMessage());
}

function watchFolder(folder: string, changed: (file: string | null) => void): ReturnType<typeof watch> | undefined {
  try {
    mkdirSync(folder, { recursive: true });
    const watcher = watch(folder, (_event, file) => changed(typeof file === "string" ? file : null));
    watcher.on("error", () => {});
    return watcher;
  } catch (e) {
    console.error(`  rooms: cannot watch ${folder}: ${e instanceof Error ? e.message : e}`);
    return undefined;
  }
}

// Which file is the draft, and which agent (if any) is writing it. The
// designer agent will point this at room.json in its own folder.
export function setDraft(file: string, agent: string): void {
  draftWatch?.close();
  clearTimeout(settle);
  draftFile = file;
  draftAgent = agent;
  draft = null;
  lastGood = null;
  const name = basename(file);
  draftWatch = watchFolder(join(file, ".."), (changed) => {
    if (changed !== null && changed !== name) return;
    clearTimeout(settle);
    settle = setTimeout(() => readDraft(true), SETTLE_MS);
  });
  if (existsSync(file)) readDraft(false);
}

export function startRooms(send: Send): void {
  broadcastAll = send;
  // The user's library: tell everyone when a room is added, changed or removed.
  watchFolder(KEPT_DIR, () => {
    clearTimeout(listTimer);
    listTimer = setTimeout(() => broadcastAll(roomsMessage()), SETTLE_MS);
  });
  setDraft(draftFile, "");
}

// A viewer's message about rooms. True if it was one (and has been dealt with).
export function handleRoomMessage(viewer: RoomViewer, msg: Record<string, unknown>, others: (message: Record<string, unknown>) => void): boolean {
  if (msg.type === "get_room") {
    const id = typeof msg.id === "string" ? msg.id : "";
    if (id === "draft") {
      if (lastGood) viewer.send(roomMessage("draft", lastGood));
      else viewer.send(problemMessage("draft", draft?.revision ?? 0, draft ? draft.errors : ["no room is being made"]));
      return true;
    }
    const found = library().find((room) => room.id === id);
    if (!found) viewer.send(problemMessage(id.slice(0, 40), 0, ["there is no room with this id"]));
    else if (!found.ok) viewer.send(problemMessage(found.id, 0, [found.problem]));
    else viewer.send(roomMessage(found.id, { revision: 1, cost: found.cost, warnings: found.warnings, recipe: found.recipe! }));
    return true;
  }
  if (msg.type === "watch_room") {
    if (msg.on === true) {
      watchers.add(viewer);
      // What it would have been sent had it been watching already.
      if (lastGood) viewer.send(roomMessage("draft", lastGood));
      if (draft && !draft.ok) viewer.send(problemMessage("draft", draft.revision, draft.errors));
    } else watchers.delete(viewer);
    return true;
  }
  if (msg.type === "room_status") {
    // What a headset found when it built a room. Passed on, and kept for
    // viewers that connect later.
    const problem = typeof msg.problem === "string" ? msg.problem.slice(0, 300) : "";
    lastStatus = {
      type: "room_status",
      id: typeof msg.id === "string" ? msg.id.slice(0, 40) : "",
      revision: typeof msg.revision === "number" ? msg.revision : 0,
      ok: msg.ok === true,
      level: typeof msg.level === "number" ? msg.level : 0,
      fps: typeof msg.fps === "number" ? Math.round(msg.fps * 10) / 10 : 0,
      worstMs: typeof msg.worstMs === "number" ? Math.round(msg.worstMs * 10) / 10 : 0,
      problem,
    };
    others(lastStatus);
    return true;
  }
  return false;
}

// What a viewer is told about rooms when it connects.
export function roomsHello(): Record<string, unknown>[] {
  return lastStatus ? [roomsMessage(), lastStatus] : [roomsMessage()];
}

export function forgetRoomViewer(viewer: RoomViewer): void {
  watchers.delete(viewer);
}

// ---- keeping and removing rooms, and what the designer needs to know ----

// Where things stand with the draft, for whoever is making it (roomstudio.ts).
export function draftState(): { file: string; agent: string; revision: number; ok: boolean; errors: string[]; hasGood: boolean; name: string } {
  return {
    file: draftFile,
    agent: draftAgent,
    revision: draft?.revision ?? 0,
    ok: draft?.ok ?? false,
    errors: draft?.errors ?? [],
    hasGood: lastGood !== null,
    name: lastGood ? String(lastGood.recipe.name) : "",
  };
}

// What a headset last found when it built the draft, or null.
export function draftStatus(): { revision: number; ok: boolean; level: number; fps: number; problem: string } | null {
  if (!lastStatus || lastStatus.id !== "draft") return null;
  return { revision: Number(lastStatus.revision), ok: lastStatus.ok === true, level: Number(lastStatus.level), fps: Number(lastStatus.fps), problem: String(lastStatus.problem ?? "") };
}

// Tells every viewer the list of rooms and who is writing the draft.
export function tellRooms(): void {
  broadcastAll(roomsMessage());
}

// The draft goes back to being the file in the studio folder, written by nobody.
export function resetDraft(): void {
  setDraft(join(STUDIO_DIR, "room.json"), "");
  broadcastAll(roomsMessage());
}

// An id made from a name: "Snow Hill!" -> "snow-hill".
export function idFromName(name: string): string {
  return name.toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-+|-+$/g, "").slice(0, 32);
}

// Copies the last good draft into the user's library, under a name. Gives the
// id it was kept as, or the reason it was not. Only ever called for a viewer:
// the designer never writes the library.
export function keepDraft(name: unknown, replace: boolean): { ok: true; id: string; name: string } | { ok: false; problem: string } {
  if (!lastGood) return { ok: false, problem: "there is no good room being made to keep" };
  const shown = (typeof name === "string" && name.trim() ? name.trim() : String(lastGood.recipe.name)).slice(0, 40);
  const id = idFromName(shown);
  if (!validId(id)) return { ok: false, problem: "the name needs at least one letter or digit" };
  const all = library();
  if (all.some((room) => room.source === "builtin" && room.id === id)) return { ok: false, problem: `"${shown}" is the name of a room that comes with Nebula; choose another` };
  if (all.some((room) => room.source === "kept" && room.id === id) && !replace) return { ok: false, problem: `there is already a room kept as "${shown}"` };
  try {
    mkdirSync(KEPT_DIR, { recursive: true });
    writeFileSync(join(KEPT_DIR, `${id}.json`), JSON.stringify({ ...lastGood.recipe, id, name: shown }, null, 1) + "\n", { mode: 0o600 });
  } catch (e) {
    return { ok: false, problem: `it could not be saved: ${e instanceof Error ? e.message : e}` };
  }
  broadcastAll(roomsMessage());
  return { ok: true, id, name: shown };
}

// Removes a room the user kept. Never a built-in one, and only a plain file in the library.
export function removeKept(id: unknown): string | null {
  if (!validId(id)) return "that is not a room's id";
  const file = join(KEPT_DIR, `${id}.json`);
  try {
    if (!lstatSync(file).isFile()) return "that is not a kept room";
    rmSync(file);
  } catch {
    return "there is no kept room with that id";
  }
  broadcastAll(roomsMessage());
  return null;
}
