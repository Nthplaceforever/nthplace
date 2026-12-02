// Run with:  npm test   (from the brain folder)
//
// Making rooms (src/roomstudio.ts and the keeping half of src/rooms.ts), with no
// model called: the studio folder is made right, a draft is kept under a name
// and removed again, built-in rooms cannot be replaced, and what an agent is
// told to read (FORMAT.md) says nothing the checker refuses.

import { execFileSync } from "node:child_process";
import { existsSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const home = mkdtempSync(join(tmpdir(), "nebula-studio-"));
process.env.NTHPLACE_HOME = home;
const rooms = await import("../src/rooms.ts");
const studio = await import("../src/roomstudio.ts");
const here = (p) => fileURLToPath(new URL(p, import.meta.url));

let wrong = 0;
let total = 0;
function check(what, got, expected) {
  total++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n  got      ${JSON.stringify(got)}\n  expected ${JSON.stringify(expected)}`);
}
const wait = (ms) => new Promise((r) => setTimeout(r, ms));

// ---- the studio folder ----
studio.prepareStudio();
const dir = rooms.STUDIO_DIR;
check("the studio has the format, an empty room and the examples", [existsSync(join(dir, "FORMAT.md")), existsSync(join(dir, "room.json")), readdirSync(join(dir, "examples")).sort()], [true, true, ["deep-field.json", "nebula.json", "silver-lattice.json", "stars.json"]]);
check("the empty room is a good room", rooms.readRoomFile(join(dir, "room.json")).ok, true);
check("the studio is a repository with nothing uncommitted", execFileSync("git", ["-C", dir, "status", "--porcelain"], { encoding: "utf8" }), "");
studio.prepareStudio(); // a second time changes nothing and does not fail
check("preparing it again is harmless", execFileSync("git", ["-C", dir, "rev-list", "--count", "HEAD"], { encoding: "utf8" }).trim(), "1");

// ---- names ----
check("an id from a name", [rooms.idFromName("Snow Hill!"), rooms.idFromName("  Endless   Hall 2 "), rooms.idFromName("???")], ["snow-hill", "endless-hall-2", ""]);

// ---- keeping and removing ----
rooms.startRooms(() => {});
const draft = join(home, "draft.json");
writeFileSync(draft, JSON.stringify({ format: 1, id: "hall", name: "Hall", ground: { type: "grid", radius: 30 } }));
rooms.setDraft(draft, "room-maker");
check("the draft says who writes it", [rooms.draftState().agent, rooms.draftState().hasGood, rooms.roomsMessage().draft.agent], ["room-maker", true, "room-maker"]);
const kept = rooms.keepDraft("Endless Hall", false);
check("kept under the name given", [kept.ok, kept.id, kept.name], [true, "endless-hall", "Endless Hall"]);
const file = JSON.parse(readFileSync(join(rooms.KEPT_DIR, "endless-hall.json"), "utf8"));
check("the kept file carries the new id and name", [file.id, file.name, file.ground.type], ["endless-hall", "Endless Hall", "grid"]);
check("it is in the library, good", rooms.roomsMessage().rooms.filter((r) => r.id === "endless-hall").map((r) => [r.source, r.ok]), [["kept", true]]);
check("keeping the same name again is refused", rooms.keepDraft("Endless Hall", false).ok, false);
check("unless told to replace", rooms.keepDraft("Endless Hall", true).ok, true);
check("a built-in room's name is refused", [rooms.keepDraft("Nebula", true).ok, rooms.keepDraft("Silver Lattice", true).ok], [false, false]);
check("a name with no letters is refused", rooms.keepDraft("!!!", true).ok, false);
check("with no name it keeps the recipe's own", rooms.keepDraft("", true).id, "hall");

check("a built-in room cannot be removed", typeof rooms.removeKept("nebula"), "string");
check("nor a path", [typeof rooms.removeKept("../config"), typeof rooms.removeKept("a/b")], ["string", "string"]);
check("a kept room can", [rooms.removeKept("endless-hall"), existsSync(join(rooms.KEPT_DIR, "endless-hall.json"))], [null, false]);
check("removing it twice says so", typeof rooms.removeKept("endless-hall"), "string");
check("the built-in rooms are still there", rooms.roomsMessage().rooms.filter((r) => r.source === "builtin").length, 4);

// ---- a bad draft does not replace the last good one ----
writeFileSync(draft, JSON.stringify({ format: 1, id: "hall", name: "Hall", ground: { type: "lava" } }));
await wait(900);
const state = rooms.draftState();
check("a bad save is refused with its reason, and the good room stays", [state.ok, state.errors.length > 0, state.hasGood, rooms.keepDraft("Still good", true).ok], [false, true, true, true]);
rooms.resetDraft();
check("after a reset nobody writes the draft", [rooms.draftState().agent, rooms.draftState().hasGood], ["", true]);

// ---- how a room arrives ----
const arriving = (arrive) => rooms.checkRoom({ format: 1, id: "a", name: "A", arrive });
check("arrive is read", [arriving({ type: "grow", seconds: 4 }).ok, arriving({ type: "grow", seconds: 4 }).recipe.arrive], [true, { type: "grow", seconds: 4 }]);
check("with none given a room does not arrive", rooms.checkRoom({ format: 1, id: "a", name: "A" }).recipe.arrive, { type: "none", seconds: 3 });
check("an unknown way to arrive is refused", [arriving({ type: "explode" }).ok, arriving({ type: "fade", speed: 2 }).ok], [false, false]);
check("too long is moved into range", arriving({ type: "rise", seconds: 60 }).recipe.arrive.seconds, 8);

// ---- messages ----
const failures = [];
check("an unknown message is not the studio's", studio.handleStudioMessage({ type: "prompt" }, (m) => failures.push(m)), false);
check("removing a room that is not there fails with a reason", [studio.handleStudioMessage({ type: "remove_room", id: "nope" }, (m) => failures.push(m)), failures.length], [true, 1]);

// ---- what the agent is told ----
const format = readFileSync(here("../rooms-studio/FORMAT.md"), "utf8");
for (const word of ["box", "frame", "cylinder", "cone", "ball", "crystal", "ring", "card", "blade", "tree", "mesh", "tube", "terrain", "pattern", "vertices", "triangles", "path", "ribbon", "resolution", "bowl", "terraces", "ridges", "cliffColor", "stripes", "checker", "noise", "rings", "gradient", "ember", "firefly", "snow", "dust", "wind", "fire", "crickets", "rain", "stream", "hum", "chimes", "drift", "rotate", "pulse", "flicker", "single", "grid", "scatter", "disc", "fade", "grow", "rise", "nebula", "sun", "planets", "platform", "gas", "rock", "rings", "core"])
  check(`FORMAT.md names "${word}"`, format.includes("`" + word + "`") || format.includes('"' + word + '"'), true);
check("FORMAT.md does not offer what is not built", /"agents"|calm zone/i.test(format), false);
// Every room used to come out as the same painted nebula, sun, ringed planet and glass floor (2026-12-02).
check("FORMAT.md no longer prescribes one look", [/Start from the sky/i.test(format), /One huge thing/i.test(format), /examples show the file format only|show the file format only/i.test(format)], [false, false, true]);
const brief = readFileSync(here("../src/roomstudio.ts"), "utf8").match(/const BRIEF = `([^`]*)`/)?.[1] ?? "";
check("the brief no longer says to build on the painted sky", [brief.length > 200, /build the room on the painted sky/i.test(brief), /Do not imitate them/.test(brief), /mesh/.test(brief) && /terrain/.test(brief) && /tube/.test(brief)], [true, false, true, true]);

console.log(`${total - wrong} of ${total} room studio checks correct`);
try {
  rmSync(home, { recursive: true, force: true });
} catch {}
process.exit(wrong ? 1 : 0);
