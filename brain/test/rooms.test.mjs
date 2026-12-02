// Run with:  npm test   (from the brain folder)
//
// Rooms (src/rooms.ts): a recipe is checked whole, with every problem named;
// the built-in rooms are good and are the same files the headset carries; the
// library and the draft file are read safely; a good draft reaches a viewer
// that is watching, a bad one reaches it as a problem, and a half-written one
// is given time.

import { mkdtempSync, mkdirSync, readFileSync, symlinkSync, writeFileSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

// The brain's folder for this test only. Must be set before rooms.ts is loaded.
const home = mkdtempSync(join(tmpdir(), "nebula-rooms-"));
process.env.NTHPLACE_HOME = home;
const rooms = await import("../src/rooms.ts");
const { checkRoom, checkRoomText, readRoomFile, roomsMessage, startRooms, handleRoomMessage, forgetRoomViewer, KEPT_DIR, STUDIO_DIR } = rooms;

let wrong = 0;
let total = 0;
function check(what, got, expected) {
  total++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}
const has = (list, part) => list.some((line) => line.includes(part));
const sleep = (ms) => new Promise((done) => setTimeout(done, ms));

const here = (path) => fileURLToPath(new URL(path, import.meta.url));
const nebulaText = readFileSync(here("../rooms/nebula.json"), "utf8");
const starsText = readFileSync(here("../rooms/stars.json"), "utf8");
const nebula = () => JSON.parse(nebulaText);
const bare = { format: 1, id: "bare", name: "Bare" };

// ---- the built-in rooms ----
const latticeText = readFileSync(here("../rooms/silver-lattice.json"), "utf8");
const lattice = () => JSON.parse(latticeText);
// Two rooms that were parked (not offered any more) but still exercise motion, lit shading, particles and sound.
const emberText = readFileSync(here("../../docs/room-examples/ember-ring.json"), "utf8");
const ember = () => JSON.parse(emberText);
const groveText = readFileSync(here("../../docs/room-examples/dusk-grove.json"), "utf8");
check("the parked rooms are still good recipes", [checkRoomText(emberText).ok, checkRoomText(groveText).ok], [true, true]);
for (const [id, text] of [["nebula", nebulaText], ["stars", starsText], ["silver-lattice", latticeText]]) {
  const result = checkRoomText(text);
  check(`${id}: good`, [result.ok, result.errors, result.warnings], [true, [], []]);
  check(`${id}: the headset carries the same file`, readFileSync(here(`../../body/Assets/Resources/Rooms/${id}.json`), "utf8").replace(/\r\n/g, "\n"), text.replace(/\r\n/g, "\n"));
}
check("nebula costs 16 (clouds 5, 8000 stars 8, three draw calls)", checkRoomText(nebulaText).cost, 16);
check("stars costs 11 (8000 stars 8, three draw calls)", checkRoomText(starsText).cost, 11);

// ---- defaults ----
const filled = checkRoom(bare);
check("a bare recipe is good", [filled.ok, filled.warnings], [true, []]);
check("default seed", filled.recipe.seed, 4477);
check("default background", filled.recipe.background, [0.012, 0.014, 0.022]);
check("default grade", filled.recipe.grade, { exposure: 1, saturation: 1, tint: [1, 1, 1] });
check("default clouds are off", filled.recipe.sky.clouds.brightness, 0);
check("default cloud colours: one blue", filled.recipe.sky.clouds.colours.length, 1);
check("default star tint: white", filled.recipe.sky.stars.tints, [{ color: [1, 1, 1], share: 1 }]);
check("default band", [filled.recipe.sky.band.tiltDeg, filled.recipe.sky.band.spreadDeg, filled.recipe.sky.band.wideFactor], [55, 6, 2.2]);
check("default shooting stars are off", filled.recipe.sky.shooting.enabled, false);
check("a bare room costs 1 (the stars' draw call)", filled.cost, 1);
check("normalising a good recipe changes nothing", checkRoom(checkRoom(nebula()).recipe).recipe, checkRoom(nebula()).recipe);

// ---- refused, with the field named ----
const errors = (change) => {
  const recipe = nebula();
  change(recipe);
  const result = checkRoom(recipe);
  return result.ok ? ["(accepted)"] : result.errors;
};
check("not an object", checkRoom([1, 2]).ok, false);
check("not JSON", has(checkRoomText("{ not json").errors, "not valid JSON"), true);
check("too large", has(checkRoomText(JSON.stringify({ ...bare, description: "x".repeat(270_000) })).errors, "larger than 256 KB"), true);
check("format 2", has(errors((r) => (r.format = 2)), "format must be 1"), true);
check("no id", has(errors((r) => delete r.id), "id must be"), true);
check("bad id", has(errors((r) => (r.id = "My Room")), "id must be"), true);
check("no name", has(errors((r) => delete r.name), "name must be"), true);
check("long name", has(errors((r) => (r.name = "n".repeat(41))), "name must be"), true);
check("unknown field at the top", has(errors((r) => (r.script = "x")), "script is not a field"), true);
check("unknown field deep down", has(errors((r) => (r.sky.clouds.colour = 1)), "sky.clouds.colour is not a field"), true);
check("wrong type: text for a number", has(errors((r) => (r.sky.stars.count = "many")), "sky.stars.count must be a number"), true);
check("wrong type: a fraction for a count", has(errors((r) => (r.sky.stars.count = 10.5)), "sky.stars.count must be a whole number"), true);
check("wrong type: a number for a section", has(errors((r) => (r.sky.clouds = 3)), "sky.clouds must be an object"), true);
check("wrong type: colour with two numbers", has(errors((r) => (r.background = [0, 0])), "background must be a colour"), true);
check("wrong type: a list of lists", has(errors((r) => (r.sky.gradient = [[0, 1]])), "sky.gradient[0] must be an object"), true);
check("wrong type: enabled", has(errors((r) => (r.sky.shooting.enabled = "yes")), "sky.shooting.enabled must be true or false"), true);
check("NaN cannot be written in JSON, null is refused", has(errors((r) => (r.seed = null)), "seed must be a number"), true);
check("too many cloud colours", has(errors((r) => (r.sky.clouds.colours = Array.from({ length: 7 }, (_, i) => ({ at: i / 10, color: [0, 0, 1] })))), "the most is 6"), true);
check("cloud colours must rise", has(errors((r) => (r.sky.clouds.colours[1].at = -0.9)), "sky.clouds.colours[1].at must be higher"), true);
check("gradient must rise", has(errors((r) => (r.sky.gradient = [{ at: 10, color: [0, 0, 0] }, { at: 10, color: [0, 0, 0] }])), "sky.gradient[1].at must be higher"), true);
check("a gradient stop needs its colour", has(errors((r) => (r.sky.gradient = [{ at: 10 }])), "sky.gradient[0].color is missing"), true);
check("too many tints", has(errors((r) => r.sky.stars.tints.push({ color: [1, 1, 1], share: 0 })), "the most is 3"), true);
check("tint shares over 1", has(errors((r) => (r.sky.stars.tints[1].share = 0.95)), "add up to more than 1"), true);
check("star cap", has(errors((r) => ((r.sky.stars.count = 6000), (r.sky.band.count = 6000))), "the cap is 10000"), true);
check("agents cannot be built yet, so it is refused", has(errors((r) => (r.agents = {})), "agents: this version"), true);

// ---- ground, haze, geometry ----
const shaped = (change) => {
  const recipe = lattice();
  change(recipe);
  const result = checkRoom(recipe);
  return result.ok ? ["(accepted)"] : result.errors;
};
const latticeCheck = checkRoom(lattice());
check("silver lattice: 245 frames, 144 lights, 8 rails; 8 draw calls with its dust; cost 30", [latticeCheck.cost, latticeCheck.recipe.geometry.map((l) => rooms.layerCost(l).copies), latticeCheck.recipe.geometry.map((l) => rooms.layerCost(l).draws)], [30, [245, 144, 8], [4, 1, 1]]);
check("triangles of each shape", ["box", "frame", "cylinder", "cone", "ball", "crystal", "ring", "card", "blade", "tree"].map((s) => rooms.trianglesEach(s, 8)), [12, 144, 32, 16, 64, 8, 64, 2, 1, 48]);
check("a ball of three segments still has two stacks", rooms.trianglesEach("ball", 3), 12);
check("layer defaults", [latticeCheck.recipe.geometry[2].layout.faceCenter, latticeCheck.recipe.geometry[2].jitter.scaleMax, latticeCheck.recipe.geometry[0].mirror, latticeCheck.recipe.geometry[1].shading], [true, 1, { axes: "", at: [0, 0, 0], dim: 0.6 }, "shaded"]);
check("color2 defaults to color", checkRoom({ ...bare, geometry: [{ name: "a", shape: "box", color: [0.5, 0.4, 0.3], layout: { center: [8, 0, 0] } }] }).recipe.geometry[0].color2, [0.5, 0.4, 0.3]);
check("ground and haze defaults", [filled.recipe.ground.type, filled.recipe.ground.edgeColor, filled.recipe.haze.amount, filled.recipe.haze.color, filled.recipe.lights.sun.elevationDeg], ["none", [0.012, 0.014, 0.022], 0, [0.012, 0.014, 0.022], 50]);
check("a ground costs one draw call", checkRoom({ ...bare, ground: { type: "disc" } }).cost, 2);
check("ground: unknown type", has(shaped((r) => (r.ground = { type: "water" })), "ground.type must be one of: none, disc, grid"), true);
check("haze: end must be past start", checkRoom({ ...bare, haze: { start: 30, end: 10, amount: 1 } }).recipe.haze.end, 31);
check("layer: no name", has(shaped((r) => delete r.geometry[0].name), "geometry[0].name must be text"), true);
check("layer: two with one name", has(shaped((r) => (r.geometry[1].name = "frames")), "another layer is already named frames"), true);
check("layer: unknown shape", has(shaped((r) => (r.geometry[0].shape = "statue")), "geometry[0].shape must be one of"), true);
check("layer: unknown field", has(shaped((r) => (r.geometry[0].texture = "wood.png")), "geometry[0].texture is not a field"), true);
check("layer: size must be three numbers", has(shaped((r) => (r.geometry[0].size = 2)), "geometry[0].size must be three numbers"), true);
check("layer: count must be whole", has(shaped((r) => (r.geometry[0].layout.count = [7, 5.5, 7])), "geometry[0].layout.count must be three whole numbers"), true);
check("layer: mirror axes", has(shaped((r) => (r.geometry[2].mirror.axes = "xx")), "mirror.axes must be made of x, y and z"), true);

// ---- motion, particles, point lights, sound ----
const fired = (change) => {
  const recipe = ember();
  change(recipe);
  const result = checkRoom(recipe);
  return result.ok ? ["(accepted)"] : result.errors;
};
const emberCheck = checkRoom(ember());
check("ember ring costs 43, dusk grove 21 (as the plan worked out)", [emberCheck.cost, checkRoomText(groveText).cost], [43, 21]);
check("motion: filled in", emberCheck.recipe.geometry[0].motion, [{ type: "flicker", axis: [0, 1, 0], speed: 2.3, amount: 0.35, phase: 0 }]);
check("motion: a layer without any has an empty list", emberCheck.recipe.geometry[2].motion, []);
check("motion: unknown type", has(fired((r) => (r.geometry[0].motion[0].type = "explode")), "geometry[0].motion[0].type must be one of: drift, rotate, pulse, flicker"), true);
check("motion: type is required", has(fired((r) => delete r.geometry[0].motion[0].type), "geometry[0].motion[0].type is missing"), true);
check("motion: at most two", has(fired((r) => (r.geometry[0].motion = [{ type: "pulse" }, { type: "pulse" }, { type: "pulse" }])), "the most is 2"), true);
check("motion: no direction", has(fired((r) => (r.geometry[0].motion = [{ type: "drift", axis: [0, 0, 0], amount: 2 }])), "motion[0].axis has no direction"), true);
const speeds = (motion) => {
  const recipe = ember();
  recipe.geometry[0].motion = [motion];
  const result = checkRoom(recipe);
  return [result.recipe.geometry[0].motion[0].speed, result.recipe.geometry[0].motion[0].amount, result.warnings.length];
};
check("motion: a flicker is never faster than three a second, nor deeper than 0.35", speeds({ type: "flicker", speed: 20, amount: 1 }), [3, 0.35, 2]);
check("motion: a drift is never faster than 0.2 m/s", speeds({ type: "drift", speed: 5, amount: 4 }), [0.2, 4, 1]);
check("motion: a turn is never faster than 6 degrees a second", speeds({ type: "rotate", speed: 90 }), [6, 0, 1]);
check("motion: a pulse dims by half at most, once a second at most", speeds({ type: "pulse", speed: 4, amount: 0.9 }), [1, 0.5, 2]);
check("lit shading is accepted", emberCheck.recipe.geometry[2].shading, "lit");
check("lit cap", has(fired((r) => ((r.geometry[2].segments = 16), (r.geometry[2].layout.number = 200))), "\"lit\" shading is over the cap of 20000"), true);
check("point lights: filled in", emberCheck.recipe.lights.points[0], { position: [-5.5, 0.9, -2], color: [1, 0.42, 0.1], intensity: 1.8, range: 7, flicker: 0.3, speed: 2 });
check("point lights: two at most", has(fired((r) => r.lights.points.push({ position: [0, 1, 5] })), "lights.points has 3 entries; the most is 2"), true);
check("point lights: a place is required", has(fired((r) => delete r.lights.points[0].position), "lights.points[0].position is missing"), true);
check("point lights: flicker clamped", checkRoom({ ...bare, lights: { points: [{ position: [0, 1, 5], flicker: 1, speed: 30 }] } }).recipe.lights.points[0].flicker, 0.35);
check("a point light costs 8", checkRoom({ ...bare, lights: { points: [{ position: [0, 1, 5] }] } }).cost, 9);
check("particles: an emitter takes its kind's ways", emberCheck.recipe.particles[0], { kind: "ember", count: 500, color: [1, 0.45, 0.1], size: 0.035, region: { shape: "ring", center: [0, 1.2, 0], size: [10, 4, 10], radius: 6.5, thickness: 1.2 }, velocity: [0, 0.5, 0], wander: 0.1, lifeMin: 2, lifeMax: 5, twinkle: 0.5 });
check("particles: its own colour wins", emberCheck.recipe.particles[1].color, [0.4, 0.2, 0.12]);
check("particles: kind is required", has(fired((r) => delete r.particles[0].kind), "particles[0].kind is missing"), true);
check("particles: unknown kind", has(fired((r) => (r.particles[0].kind = "smoke")), "particles[0].kind must be one of: ember, firefly, snow, dust"), true);
check("particles: unknown field", has(fired((r) => (r.particles[0].texture = "spark.png")), "particles[0].texture is not a field"), true);
check("particles: six emitters at most", has(fired((r) => (r.particles = Array.from({ length: 7 }, () => ({ kind: "dust", count: 1 })))), "the most is 6"), true);
check("particles: cap on how many", has(fired((r) => (r.particles = [{ kind: "dust", count: 800, size: 0.005 }, { kind: "snow", count: 800, size: 0.005 }])), "1600 in total is over the cap of 1500"), true);
check("particles: cap on cover", has(fired((r) => (r.particles[0].size = 0.15)), "of the view; the cap is 0.05"), true);
check("particles: one emitter is clamped to 800", checkRoom({ ...bare, particles: [{ kind: "snow", count: 5000, size: 0.005 }] }).recipe.particles[0].count, 800);
check("particles cost 1 per 50 and a draw call each", checkRoom({ ...bare, particles: [{ kind: "snow", count: 100, size: 0.01 }] }).cost, 4);
check("sound: filled in", emberCheck.recipe.sound, [{ bed: "fire", volume: 0.3 }]);
check("sound: unknown bed", has(fired((r) => (r.sound = [{ bed: "music.mp3" }])), "sound[0].bed must be one of: wind, fire, crickets, rain, stream, hum, chimes"), true);
check("sound: two beds at most", has(fired((r) => (r.sound = [{ bed: "wind" }, { bed: "rain" }, { bed: "hum" }])), "the most is 2"), true);
check("sound: never loud", checkRoom({ ...bare, sound: [{ bed: "rain", volume: 3 }] }).recipe.sound[0].volume, 0.5);
check("the budget holds the mix: every maximum at once is refused", has(checkRoom({ ...bare, lights: { points: [{ position: [0, 1, 5] }, { position: [0, 1, -5] }] }, particles: Array.from({ length: 5 }, () => ({ kind: "dust", count: 300, size: 0.005 })), geometry: Array.from({ length: 5 }, (_, i) => ({ name: "g" + i, shape: "frame", shading: i === 0 ? "lit" : "shaded", layout: { type: "grid", center: [0, 2, 0], count: [5, i === 0 ? 5 : 6, 5], spacing: [4, 4, 4] } })) }).errors, "points; the budget is 100"), true);
check("too many layers", has(shaped((r) => (r.geometry = Array.from({ length: 17 }, (_, i) => ({ name: "l" + i, shape: "box", layout: { center: [9, 0, 0] } })))), "the most is 16"), true);
check("triangle cap", has(shaped((r) => (r.geometry[0].layout.count = [12, 6, 12])), "triangles in total is over the cap of 120000"), true);
check("copy cap", has(shaped((r) => ((r.geometry[1].shape = "blade"), (r.geometry[1].layout = { type: "scatter", number: 2000, radius: 20 }), (r.geometry[1].mirror = { axes: "x" }))), "shape copies in total is over the cap of 3000"), true);
check("glow cap", has(shaped((r) => (r.geometry[1].size = [3, 3, 3])), "glowing layers"), true);
check("reach: nothing past 60 m", has(shaped((r) => (r.geometry[0].layout.spacing = [20, 5, 20])), "from the centre; the furthest allowed is 60"), true);
check("draw call cap", has(shaped((r) => (r.geometry = Array.from({ length: 6 }, (_, i) => ({ name: "big" + i, shape: "frame", layout: { type: "grid", center: [0, 2, 0], count: [5, 4, 5], spacing: [4, 4, 4] } })))), "draw calls; the cap is 24"), true);
check("mirrors double the copies", rooms.layerCost(checkRoom({ ...bare, geometry: [{ name: "m", shape: "box", layout: { type: "ring", number: 10 }, mirror: { axes: "xyz" } }] }).recipe.geometry[0]).copies, 80);
check("every problem is listed, not only the first", errors((r) => ((r.format = 3), (r.id = "X"), (r.extra = 1))).length, 3);

// ---- shapes given as data: mesh, tube, terrain; patterns ----
const box = { vertices: [-1, 0, -1, 1, 0, -1, 1, 0, 1, -1, 0, 1, -1, 2, -1, 1, 2, -1, 1, 2, 1, -1, 2, 1], triangles: [0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4, 1, 2, 6, 1, 6, 5, 2, 3, 7, 2, 7, 6, 3, 0, 4, 3, 4, 7] };
const withLayer = (layer) => checkRoom({ ...bare, geometry: [{ name: "x", layout: { center: [0, 0, 8] }, ...layer }] });
const refusals = (layer) => {
  const result = withLayer(layer);
  return result.ok ? ["(accepted)"] : result.errors;
};
const meshRoom = withLayer({ shape: "mesh", mesh: box });
check("mesh: a good one is accepted", [meshRoom.ok, meshRoom.errors], [true, []]);
check("mesh: counted by its own triangles", rooms.shapeTriangles(meshRoom.recipe.geometry[0]), 12);
check("mesh: filled in", [meshRoom.recipe.geometry[0].mesh.colors, meshRoom.recipe.geometry[0].mesh.smooth], [[], false]);
check("mesh: its extent comes from its points, times size", rooms.layerExtent(withLayer({ shape: "mesh", mesh: box, size: [2, 1, 3] }).recipe.geometry[0]), [2, 2, 3]);
check("mesh: copies multiply its triangles", rooms.layerCost(withLayer({ shape: "mesh", mesh: box, layout: { type: "ring", number: 10, radius: 8 } }).recipe.geometry[0]).triangles, 120);
check("mesh: per-vertex colours", withLayer({ shape: "mesh", mesh: { ...box, colors: box.vertices.map(() => 0.5) } }).ok, true);
check("mesh: missing", has(refusals({ shape: "mesh" }), "geometry[0].mesh is missing"), true);
check("mesh: a list of lists is refused with the flat form shown", has(refusals({ shape: "mesh", mesh: { vertices: [[0, 0, 0], [1, 0, 0], [0, 1, 0]], triangles: [0, 1, 2] } }), "geometry[0].mesh.vertices must be one flat list"), true);
check("mesh: not a multiple of three", has(refusals({ shape: "mesh", mesh: { vertices: [0, 0, 0, 1, 0], triangles: [0, 1, 2] } }), "geometry[0].mesh.vertices has 5 numbers; it must be a multiple of 3"), true);
check("mesh: an index past the last vertex", has(refusals({ shape: "mesh", mesh: { vertices: [0, 0, 0, 1, 0, 0, 0, 1, 0], triangles: [0, 1, 3] } }), "geometry[0].mesh.triangles[2] is 3, outside 0 to 2"), true);
check("mesh: an index that is not whole", has(refusals({ shape: "mesh", mesh: { vertices: [0, 0, 0, 1, 0, 0, 0, 1, 0], triangles: [0, 1, 1.5] } }), "geometry[0].mesh.triangles[2] must be a whole number"), true);
check("mesh: a point too far", has(refusals({ shape: "mesh", mesh: { vertices: [0, 0, 0, 1, 0, 0, 0, 99, 0], triangles: [0, 1, 2] } }), "geometry[0].mesh.vertices[7] is 99, outside -40 to 40"), true);
check("mesh: text for a number", has(refusals({ shape: "mesh", mesh: { vertices: [0, 0, 0, 1, 0, 0, 0, "1", 0], triangles: [0, 1, 2] } }), "geometry[0].mesh.vertices[7] must be a number"), true);
check("mesh: vertex cap", has(refusals({ shape: "mesh", mesh: { vertices: new Array(3 * 2001).fill(0), triangles: [0, 1, 2] } }), "has 2001 vertices; the most is 2000"), true);
check("mesh: triangle cap", has(refusals({ shape: "mesh", mesh: { vertices: [0, 0, 0, 1, 0, 0, 0, 1, 0], triangles: new Array(3 * 4001).fill(0) } }), "has 4001 triangles; the most is 4000"), true);
check("mesh: colours must match the vertices", has(refusals({ shape: "mesh", mesh: { ...box, colors: [1, 1, 1] } }), "geometry[0].mesh.colors has 1 colours for 8 vertices"), true);
check("mesh: a colour above 1", has(refusals({ shape: "mesh", mesh: { ...box, colors: box.vertices.map(() => 2) } }), "geometry[0].mesh.colors[0] is 2, outside 0 to 1"), true);
check("mesh: smooth must be true or false", has(refusals({ shape: "mesh", mesh: { ...box, smooth: "yes" } }), "geometry[0].mesh.smooth must be true or false"), true);
check("mesh: unknown field", has(refusals({ shape: "mesh", mesh: { ...box, normals: [] } }), "geometry[0].mesh.normals is not a field"), true);
check("mesh: a big one far out is refused by reach", has(refusals({ shape: "mesh", mesh: { vertices: [0, 0, 0, 30, 0, 0, 0, 30, 0], triangles: [0, 1, 2] }, layout: { center: [40, 0, 0] } }), "the furthest allowed is 60"), true);
check("mesh: copies over the triangle cap are refused whole", has(refusals({ shape: "mesh", mesh: { vertices: [0, 0, 0, 1, 0, 0, 0, 1, 0], triangles: new Array(3 * 4000).fill(0) }, layout: { type: "scatter", number: 31, radius: 20 } }), "triangles in total is over the cap of 120000"), true);

const tubeRoom = withLayer({ shape: "tube", segments: 6, tube: { path: [-5, 1, 6, 0, 4, 7, 5, 1, 6], radius: 0.3 } });
check("tube: a good one is accepted", [tubeRoom.ok, tubeRoom.errors], [true, []]);
check("tube: filled in", tubeRoom.recipe.geometry[0].tube, { path: [-5, 1, 6, 0, 4, 7, 5, 1, 6], radius: 0.3, width: 1, ribbon: false, steps: 6, closed: false, taper: 0 });
check("tube: round, 2 spans x 6 steps x 6 sides x 2, plus two caps", rooms.shapeTriangles(tubeRoom.recipe.geometry[0]), 2 * 6 * 6 * 2 + 12);
check("tube: closed has no caps", rooms.shapeTriangles(withLayer({ shape: "tube", tube: { path: [8, 1, 0, 0, 1, 8, -8, 1, 0], closed: true } }).recipe.geometry[0]), 3 * 6 * 8 * 2);
check("tube: a ribbon is two triangles a step", rooms.shapeTriangles(withLayer({ shape: "tube", tube: { path: [8, 0, 0, 0, 0, 8, -8, 0, 0], ribbon: true, steps: 4 } }).recipe.geometry[0]), 2 * 4 * 2);
check("tube: the smoothed path passes through its points", rooms.tubeCurve([0, 0, 0, 1, 2, 3, 4, 0, 0], false, 4).filter((_, i) => i % 4 === 0), [[0, 0, 0], [1, 2, 3], [4, 0, 0]]);
check("tube: extent from the smoothed path plus the radius", rooms.layerExtent(tubeRoom.recipe.geometry[0]).map((v) => Math.round(v * 100) / 100), [5.3, 4.3, 7.3]);
check("tube: path missing", has(refusals({ shape: "tube" }), "geometry[0].tube.path is missing"), true);
check("tube: one point is not a path", has(refusals({ shape: "tube", tube: { path: [0, 1, 9] } }), "geometry[0].tube.path has 1 points; it needs at least 2"), true);
check("tube: closed needs three", has(refusals({ shape: "tube", tube: { path: [0, 1, 9, 1, 1, 9], closed: true } }), "it needs at least 3"), true);
check("tube: 65 points is too many", has(refusals({ shape: "tube", tube: { path: new Array(3 * 65).fill(9) } }), "has 65 points; the most is 64"), true);
check("tube: radius clamped", withLayer({ shape: "tube", tube: { path: [0, 1, 9, 1, 1, 9], radius: 50 } }).recipe.geometry[0].tube.radius, 5);
check("tube: unknown field", has(refusals({ shape: "tube", tube: { path: [0, 1, 9, 1, 1, 9], twist: 2 } }), "geometry[0].tube.twist is not a field"), true);

const land = checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain" }] });
check("terrain: a bare one is accepted", [land.ok, land.errors], [true, []]);
check("terrain: filled in", [land.recipe.geometry[0].size, land.recipe.geometry[0].terrain], [[60, 6, 60], { resolution: 32, octaves: 4, scale: 20, ridges: 0, terraces: 0, bowl: 0, colors: [], cliffColor: [] }]);
check("terrain: 4 x 32 spokes x 63 = 8064 triangles, split in four", [rooms.shapeTriangles(land.recipe.geometry[0]), rooms.layerCost(land.recipe.geometry[0]).draws], [8064, 1]);
check("terrain: may be 120 wide", checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain", size: [110, 20, 110] }] }).ok, true);
check("terrain: measured as a disc for its reach", has(checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain", size: [120, 40, 120] }] }).errors, "a copy would be 73 m from the centre"), true);
check("terrain: other shapes may not be 120 wide", checkRoom({ ...bare, geometry: [{ name: "b", shape: "box", size: [120, 1, 1], layout: { center: [0, 0, 8] } }] }).recipe.geometry[0].size, [40, 1, 1]);
check("terrain: its height is 40 at most", checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain", size: [60, 90, 60] }] }).recipe.geometry[0].size, [60, 40, 60]);
check("terrain: resolution capped", checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain", terrain: { resolution: 500 } }] }).recipe.geometry[0].terrain.resolution, 64);
check("terrain: a full one is 32512 triangles", rooms.shapeTriangles(checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain", terrain: { resolution: 64 } }] }).recipe.geometry[0]), 32512);
check("terrain: four full ones are over the cap", has(checkRoom({ ...bare, geometry: [0, 1, 2, 3].map((i) => ({ name: "l" + i, shape: "terrain", terrain: { resolution: 64 } })) }).errors, "triangles in total is over the cap of 120000"), true);
check("terrain: height colours must rise", has(checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain", terrain: { colors: [{ at: 0.5, color: [1, 0, 0] }, { at: 0.2, color: [0, 1, 0] }] } }] }).errors, "geometry[0].terrain.colors[1].at must be higher"), true);
check("terrain: seven colours is too many", has(checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain", terrain: { colors: Array.from({ length: 7 }, (_, i) => ({ at: i / 7, color: [0, 0, 0] })) } }] }).errors, "the most is 6"), true);
check("terrain: terraces are whole", has(checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain", terrain: { terraces: 2.5 } }] }).errors, "geometry[0].terrain.terraces must be a whole number"), true);
check("terrain: it cannot drift or rotate", has(checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain", motion: [{ type: "rotate", speed: 1 }] }] }).errors, "a terrain cannot drift or rotate"), true);
check("terrain: it can pulse", checkRoom({ ...bare, geometry: [{ name: "land", shape: "terrain", motion: [{ type: "pulse", speed: 0.1, amount: 0.2 }] }] }).ok, true);

const patterned = withLayer({ shape: "box", pattern: { type: "stripes", scale: 0.5 } });
check("pattern: filled in, its colours left out", patterned.recipe.geometry[0].pattern, { type: "stripes", scale: 0.5, color: [], color2: [], axis: "y" });
check("pattern: no pattern by default", meshRoom.recipe.geometry[0].pattern.type, "none");
check("pattern: every kind is accepted", ["stripes", "checker", "noise", "rings", "gradient"].map((type) => withLayer({ shape: "box", pattern: { type, color: [1, 0, 0], color2: [0, 0, 1], axis: "x" } }).ok), [true, true, true, true, true]);
check("pattern: unknown kind", has(refusals({ shape: "box", pattern: { type: "plaid" } }), "geometry[0].pattern.type must be one of: none, stripes, checker, noise, rings, gradient"), true);
check("pattern: unknown axis", has(refusals({ shape: "box", pattern: { type: "stripes", axis: "w" } }), "geometry[0].pattern.axis must be one of: x, y, z"), true);
check("pattern: a bad colour", has(refusals({ shape: "box", pattern: { type: "stripes", color: [1, 0] } }), "geometry[0].pattern.color must be a colour"), true);
check("pattern: costs nothing", withLayer({ shape: "box", pattern: { type: "noise" } }).cost, withLayer({ shape: "box" }).cost);
check("normalising a room of data shapes changes nothing", JSON.stringify(checkRoom(checkRoom({ ...bare, geometry: [meshRoom.recipe.geometry[0], { ...tubeRoom.recipe.geometry[0], name: "t" }, land.recipe.geometry[0]] }).recipe).recipe), JSON.stringify(checkRoom({ ...bare, geometry: [meshRoom.recipe.geometry[0], { ...tubeRoom.recipe.geometry[0], name: "t" }, land.recipe.geometry[0]] }).recipe));
for (const id of ["canyon-dusk", "geode", "ribbon-tide"]) {
  const result = checkRoomText(readFileSync(here(`../../docs/room-examples/${id}.json`), "utf8"));
  check(`example ${id}: good, with no warnings`, [result.ok, result.errors, result.warnings], [true, [], []]);
}

// ---- clamped, with a warning ----
const clamped = (change, read) => {
  const recipe = nebula();
  change(recipe);
  const result = checkRoom(recipe);
  return [result.ok, read(result.recipe), result.warnings.length];
};
check("clouds too bright", clamped((r) => (r.sky.clouds.brightness = 0.9), (r) => r.sky.clouds.brightness), [true, 0.3, 1]);
check("too many stars in the field", clamped((r) => ((r.sky.stars.count = 99999), (r.sky.band.count = 0)), (r) => r.sky.stars.count), [true, 6000, 1]);
check("background too bright", clamped((r) => (r.background = [0.5, 0.01, 0.01]), (r) => r.background), [true, [0.2, 0.01, 0.01], 1]);
check("turning too fast", clamped((r) => (r.sky.turnDegPerSecond = 30), (r) => r.sky.turnDegPerSecond), [true, 1, 1]);
check("clouds: full must be above starts", clamped((r) => ((r.sky.clouds.starts = 0.4), (r.sky.clouds.full = 0.1)), (r) => r.sky.clouds.full), [true, 0.45, 1]);
check("shooting: waitMax not below waitMin", clamped((r) => ((r.sky.shooting.waitMin = 100), (r.sky.shooting.waitMax = 20)), (r) => r.sky.shooting.waitMax), [true, 100, 1]);
check("the warning names the field", has(checkRoom({ ...bare, keepClear: 1 }).warnings, "keepClear 1 is outside 3 to 10; using 3"), true);

// ---- files ----
const folder = join(home, "files");
mkdirSync(folder);
writeFileSync(join(folder, "good.json"), nebulaText);
check("a file: good", readRoomFile(join(folder, "good.json")).ok, true);
check("a file: missing", readRoomFile(join(folder, "none.json")).missing, true);
check("a file: a folder is not a file", readRoomFile(folder).errors, ["it is not a regular file"]);
writeFileSync(join(folder, "half.json"), nebulaText.slice(0, 300));
check("a file: half written counts as not parsed", readRoomFile(join(folder, "half.json")).parsed, false);
writeFileSync(join(folder, "empty.json"), "");
check("a file: empty counts as not parsed", readRoomFile(join(folder, "empty.json")).parsed, false);
writeFileSync(join(folder, "big.json"), " ".repeat(270_000));
check("a file: too large is not read", readRoomFile(join(folder, "big.json")).errors, ["the file is larger than 256 KB"]);
try {
  symlinkSync(join(folder, "good.json"), join(folder, "link.json"));
  check("a file: a link is refused", readRoomFile(join(folder, "link.json")).errors, ["it is not a regular file"]);
} catch {
  console.log("   (skipped: this Windows account may not make links, so the link check did not run)");
}

// ---- the library ----
mkdirSync(KEPT_DIR, { recursive: true });
const kept = (id, change = () => {}) => {
  const recipe = { ...nebula(), id, name: "Kept " + id };
  change(recipe);
  return JSON.stringify(recipe);
};
writeFileSync(join(KEPT_DIR, "dusk.json"), kept("dusk"));
writeFileSync(join(KEPT_DIR, "nebula.json"), kept("nebula"));
writeFileSync(join(KEPT_DIR, "other.json"), kept("not-other"));
writeFileSync(join(KEPT_DIR, "broken.json"), "{");
writeFileSync(join(KEPT_DIR, "notes.txt"), "not a room");
const listed = Object.fromEntries(roomsMessage().rooms.map((room) => [`${room.source}:${room.id}`, room]));
check("library: what is listed", Object.keys(listed).sort(), ["builtin:deep-field", "builtin:nebula", "builtin:silver-lattice", "builtin:stars", "kept:broken", "kept:dusk", "kept:nebula", "kept:other"]);
check("library: a built-in", [listed["builtin:nebula"].ok, listed["builtin:nebula"].name, listed["builtin:nebula"].cost], [true, "Nebula", 16]);
check("library: a kept room", [listed["kept:dusk"].ok, listed["kept:dusk"].name], [true, "Kept dusk"]);
check("library: a kept room may not take a built-in's id", [listed["kept:nebula"].ok, listed["kept:nebula"].problem], [false, "a built-in room already has this id"]);
check("library: file name and id must agree", listed["kept:other"].ok, false);
check("library: a broken file is listed with its problem", [listed["kept:broken"].ok, listed["kept:broken"].problem.includes("not valid JSON")], [false, true]);
check("library: no draft yet", roomsMessage().draft, null);

// ---- asking for a room ----
const viewer = () => {
  const got = [];
  return { got, send: (message) => got.push(message), types: () => got.map((m) => m.type) };
};
const toAll = [];
startRooms((message) => toAll.push(message));
const asker = viewer();
const passedOn = [];
const ask = (who, msg) => handleRoomMessage(who, msg, (m) => passedOn.push(m));
check("get_room is a room message", ask(asker, { type: "get_room", id: "dusk" }), true);
check("get_room: the recipe comes back normalised", [asker.got[0].type, asker.got[0].id, asker.got[0].cost, asker.got[0].recipe.grade.exposure], ["room", "dusk", 16, 1]);
ask(asker, { type: "get_room", id: "nowhere" });
check("get_room: unknown id", [asker.got[1].type, asker.got[1].errors], ["room_problem", ["there is no room with this id"]]);
ask(asker, { type: "get_room", id: "broken" });
check("get_room: a broken room", asker.got[2].type, "room_problem");
ask(asker, { type: "get_room", id: "draft" });
check("get_room: no draft", asker.got[3].errors, ["no room is being made"]);
ask(asker, { type: "get_room", id: 7 });
check("get_room: an id that is not text", asker.got[4].type, "room_problem");
check("other messages are left alone", ask(asker, { type: "prompt", agent: "x", text: "hi" }), false);

// ---- the draft, live ----
const draftFile = join(STUDIO_DIR, "room.json");
const watcher = viewer();
const bystander = viewer();
ask(watcher, { type: "watch_room", on: true });
check("watching with no draft sends nothing", watcher.got, []);

writeFileSync(draftFile, kept("draft-one"));
await sleep(1200);
check("a good draft reaches the watcher", [watcher.types(), watcher.got[0]?.id, watcher.got[0]?.revision, watcher.got[0]?.recipe?.id], [["room"], "draft", 1, "draft-one"]);
check("and only the watcher", bystander.got, []);
check("everyone hears there is a draft", toAll.at(-1)?.draft, { id: "draft", agent: "", revision: 1, ok: true });

writeFileSync(draftFile, kept("draft-two", (r) => (r.sky.clouds.brightness = "bright")));
await sleep(1200);
check("a bad draft reaches the watcher as a problem", [watcher.types(), watcher.got[1]?.revision, watcher.got[1]?.errors], [["room", "room_problem"], 2, ["sky.clouds.brightness must be a number"]]);
ask(asker, { type: "get_room", id: "draft" });
check("the last good draft is still what is handed out", [asker.got.at(-1).type, asker.got.at(-1).revision], ["room", 1]);
check("the list says the draft is bad", toAll.at(-1)?.draft?.ok, false);

// Half written: not JSON yet. It is given two more seconds, and is whole by then.
writeFileSync(draftFile, kept("draft-three").slice(0, 200));
await sleep(1200);
check("a half-written draft is not reported at once", watcher.types(), ["room", "room_problem"]);
writeFileSync(draftFile, kept("draft-three"));
await sleep(1500);
check("once whole it is sent", [watcher.types(), watcher.got[2]?.recipe?.id, watcher.got[2]?.revision], [["room", "room_problem", "room"], "draft-three", 3]);

// Left broken: reported after the extra time.
writeFileSync(draftFile, "{ \"format\": 1,");
await sleep(3400);
check("a draft that stays broken is reported", [watcher.types().length, watcher.got[3]?.type, has(watcher.got[3]?.errors ?? [], "not valid JSON")], [4, "room_problem", true]);

// A late watcher is brought up to date; one that stops hears no more.
const late = viewer();
ask(late, { type: "watch_room", on: true });
check("a late watcher gets the last good draft and the current problem", late.types(), ["room", "room_problem"]);
ask(watcher, { type: "watch_room", on: false });
forgetRoomViewer(late);
writeFileSync(draftFile, kept("draft-four"));
await sleep(1200);
check("after stopping, nothing more arrives", [watcher.types().length, late.types().length], [4, 2]);

// ---- a headset's report ----
check("room_status is a room message", ask(asker, { type: "room_status", id: "draft", revision: 5, ok: true, level: 0, fps: 71.84, worstMs: 19.02, problem: "x".repeat(900), extra: "dropped" }), true);
check("room_status is passed on, tidied", [passedOn.length, passedOn[0].type, passedOn[0].fps, passedOn[0].problem.length, "extra" in passedOn[0]], [1, "room_status", 71.8, 300, false]);
check("a new viewer is told the list and the last report", rooms.roomsHello().map((m) => m.type), ["rooms", "room_status"]);

console.log(`${total - wrong} of ${total} room checks correct`);
try {
  rmSync(home, { recursive: true, force: true });
} catch {}
process.exit(wrong ? 1 : 0);
