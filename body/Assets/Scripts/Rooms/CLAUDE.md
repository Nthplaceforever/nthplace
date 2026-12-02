# Rooms (`body/Assets/Scripts/Rooms/`, `brain/src/rooms.ts`)

Read the repository's own `CLAUDE.md` first. This file covers rooms on both
sides, the headset's builders and the brain's library and checker, because the
two must agree. The format and the plan are `docs/rooms-plan.md`; where the
work stands is `docs/rooms-handoff.md`; the messages are in `docs/protocol.md`
under Rooms.

- A room is data: one JSON recipe, never code. Phase 1 is built: the sky comes
  from a recipe. `RoomRecipe.cs` reads a recipe and clamps its numbers,
  `RoomSky.cs` builds the sky from it, `RoomHost.cs` shows a room and swaps to
  the next once it is ready. The app carries `Resources/Rooms/nebula.json` and
  `stars.json`; "Change the sky" steps through them (PlayerPrefs `nthplace.room`).
- The generator is part of the format: the same recipe must give the same sky,
  so never reorder a random draw in `RoomSky`. After any change there, run the
  check with the editor closed: `Unity.exe -batchmode -projectPath body
  -buildTarget Android -executeMethod Nthplace.EditorTools.RoomSkyCheck.Run
  -logFile body/Logs/sky-check.log` (exit 0 and `sky check: PASS` in the log).
- `VoidSky.cs` is the old sky, kept as the way back (PlayerPrefs
  `nthplace.sky.old` = 1) until the user has seen the new one. Do not add to it.
- Phase 2 is built: rooms reach the headset from the PC. `brain/src/rooms.ts`
  checks a recipe (every problem named by field; unknown fields and wrong types
  are errors, numbers out of range are clamped with a warning), keeps the
  library (`brain/rooms` built in, `~/.nthplace/rooms/<id>.json` kept) and watches
  the draft, `~/.nthplace/rooms-studio/room.json`. Messages are in
  `docs/protocol.md` under Rooms. `brain/rooms/*.json` and the headset's
  `Resources/Rooms/*.json` must be the same files (`npm test` checks).
- `RoomLink.cs` is the headset's end: "Change the room (sky)" steps through the
  brain's list, "Watch the room being made" shows each good draft revision
  (built out of sight, one swap every 2 s at most, a bad one leaves the room on
  show), "Back to Nebula" needs no brain. The room chosen last is saved with
  its recipe in the app's own folder. The dashboard's Rooms button shows the
  library, the draft with its problems, and what the headset reported.
- The validator refuses sections the headset cannot build (`NOT_YET` in
  `rooms.ts`). When a builder for one ships, take it off that list in the same
  change, never before.
- Checking on the headset: `node brain/test/fakebrain.mjs --agents 3 --home
  <folder>` runs the real room code on a folder of its own; put recipes in
  `<folder>/rooms` and write the draft to `<folder>/rooms-studio/room.json`. In
  the command list, type enough of a command's name that it is the only match
  before Enter (over adb, a space is `%s`).
- Phase 3 is built: a room can have a ground, haze and geometry.
  `RoomGeometry.cs` has the ten named shapes and the three made from data (`RoomShape`), where copies go
  (`RoomCopy`: layout, then jitter, random numbers always in the same order,
  seeded by the room's seed and the layer's name) and `RoomBody`, which merges
  a layer into one mesh, or four when it is over 10,000 triangles.
  `RoomGround.cs` (`RoomFloor`) makes the disc or grid. Light, haze and mirror
  dimming are baked into vertex colours, drawn by `Resources/NthplaceRoom.shader`;
  there are no lights in the scene. Glowing layers (`blend: add`) draw at queue
  2800, after everything solid and before terminals and menus.
- The room sits where the agents' layout sits (`ModeSwitch.field.content`): its
  centre is the user's place, `y = 0` is 1.2 m below the eyes at Recenter.
- Caps live in two places that must agree: the constants at the top of
  `RoomRecipe.cs` and of `brain/src/rooms.ts`, with `TrianglesEach` /
  `trianglesEach` and `Far` / `layerCost`. A recipe over a cap is refused whole.
- `RoomGuard.cs` watches the frame rate while a room shows; under 69 for five
  seconds it steps the room down and, with nothing left to switch off, goes
  back to Nebula and tells the brain. `RoomHost.Lower(level)` is where phase 4
  switches off particles (1) and lights and motion (2).
- The room check (`RoomSkyCheck.Run`, above) also covers shapes, the lattice,
  haze, ground and caps. Example rooms that are not built in:
  `docs/room-examples/`. Pictures from the headset: `docs/screens/10-` and `11-`.
- Phase 4 is built: rooms move, glow and sound.
  - `motion` on a layer: `RoomBody.Move` slides or turns the whole layer (it
    hangs under a pivot at its layout's centre) or dims it through the
    material's `_Tint`. Dimming only: never brighter than built. A copy that the
    motion could carry into `keepClear` is left out when the layer is built
    (`RoomBody.InClearSpace`).
  - `lit` shading: `Resources/NthplaceRoomLit.shader` adds up to two point lights
    vertex by vertex. `RoomBody.Light` hands it their places and strengths each
    frame as shader globals. There are still no lights in the scene. A disc
    ground is lit too when the room has point lights.
  - `RoomParticles.cs`: a particle has no memory; where it is and how bright
    comes from its number and the time. One dynamic mesh per emitter.
  - `RoomSound.cs`: seven beds made in code (eight-second loops that join
    themselves); silent while the headset is set to quiet or in Desk mode.
  - The guard's levels are real now: `RoomHost.Lower(1)` switches particles
    off, `Lower(2)` stops motion and point lights.
  - Built-in rooms: Nebula, Stars, Silver Lattice (with its pulse, dust and
    hum). Ember Ring and Dusk Grove were built too, and **parked by the user on
    2026-11-30** ("low quality, low poly"): their recipes are in
    `docs/room-examples/`, and the checks still build them, because they are
    what exercises motion, lit shading, particles and sound. Do not offer them
    again, and do not add built-in rooms of that look.
- **Where rooms are going (the user, 2026-11-30).** His favourites are Nebula
  and Silver Lattice. The demo is not a finished room: it is him at his desk
  having a new idea for a room and it being made live, by an agent, while he
  watches. His example: an endless room that is only a floor and a ceiling,
  running off evenly in every direction. The format can already say that (a
  grid ground, a grid of thin boxes overhead, haze to fade both out); it was
  tried privately and is deliberately not in the repository, so that it is new
  when he asks for it.
- **The designer is built (phase 7, 2026-11-30).** "Make a new room" in the room
  menu (and "Make a room" in the dashboard's Rooms panel) takes a few typed
  words and sends `make_room`. `brain/src/roomstudio.ts` then starts an agent
  named `room-maker` (Sonnet, medium) in its own copy of the studio, a tiny
  repository at `~/.nthplace/rooms-studio` holding `FORMAT.md`, the built-in rooms
  as examples and an empty `room.json`. That copy's `room.json` becomes the
  draft, so every save is checked and shown in a watching headset. Writing in
  its own copy is tier 1, so the user is asked nothing.
  - When its turn ends with the draft refused, never saved, or too slow in the
    headset, the brain tells it why, at most three times in a row.
  - The agent never writes the library. `keep_room`, `discard_room` and
    `remove_room` are the user's presses only (`handleStudioMessage` in
    `server.ts` takes them from viewers; nothing an agent writes reaches them).
    Throwing a room away removes the agent and its copy.
  - **`brain/rooms-studio/FORMAT.md` is all the agent knows of the format.**
    When the format changes (a new shape, field or cap), change it in the same
    commit as `RoomRecipe.cs` and `rooms.ts`. `npm test` checks it names every
    shape, particle kind, sound bed, motion and layout.
  - Rehearsed on a second brain with the user's own example (an endless floor
    and ceiling): first real room on screen after 14 s, finished in 30 to 50 s,
    about 7 to 12 saves, nothing asked of the user. On one run it placed the
    ceiling 65 m out, was refused, was told, and fixed it by itself.
  - `fakebrain.mjs` knows the three messages without a model: after
    `make_room`, save `<home>/rooms-studio/room.json` yourself to play the agent.
  - A room is built from the recipe at run time by the app that is already
    installed. Nothing goes through Unity's editor or a build, which is why it
    takes seconds. What cannot be made this way is anything the format does not
    list: new shapes, shaders, models, behaviour.
- **Arriving (`arrive`, 2026-11-30).** A recipe may say how the room comes in:
  `fade`, `grow` (outward from the user) or `rise` (from the floor up), over
  0.5 to 8 seconds. `RoomArrive.cs` drives one shader global, `_RoomArrive`,
  that both room shaders read (clip what is not reached yet, brighten the
  edge); all zeros means nothing is arriving, so tools that never run it draw
  rooms whole. The sky is not part of it. It plays when the room changes and
  when a draft's `arrive` changes, never on each save. The headset's "Make a
  new room" screen has a row to choose it (PlayerPrefs `nthplace.room.arrive`),
  passed to the room maker with the user's words. Seen working on the headset
  by screenshot (grow); fade and rise were not caught mid-way.
- **The room maker runs on Opus** (the user's choice: looks over speed).
- **A picture with no headset:** `Unity.exe -batchmode -projectPath body
  -buildTarget Android -executeMethod Nthplace.EditorTools.RoomPhoto.Run -logFile
  body/Logs/room-photo.log` (editor closed, never `-nographics`) renders every
  recipe in `Resources/Rooms` and `docs/room-examples` to
  `body/Logs/photos/<id>.png`: four views from the user's seat. Set `ROOM_PHOTO`
  to one or more recipe files (`;` between) for just those. It uses the
  headset's own builders, so shapes, colours, haze and light are right; it
  cannot show depth, movement, sound or the frame rate, and leaves out the
  Nebula's clouds.
- **The painted sky (`RoomVista.cs`, 2026-12-01).** A recipe's `sky.nebula`,
  `sky.sun`, `sky.planets` (up to 2) and `platform` are built by `RoomVista`:
  a nebula painted once into six 2048-pixel faces (`NthplaceNebulaBake.shader`,
  shown by `NthplaceNebulaSky.shader`), a sun with glare, planets shaded per
  pixel with rings, and a glass floor that mirrors the nebula. Deep Field is the
  built-in room that uses all of them. This is where room quality comes from:
  the user parked the low-poly rooms and asked for the background art to be the
  best part.
  - **The room maker knows them.** `FORMAT.md` lists the fields and their
    costs. Until 2026-12-02 its brief told it to build on the painted sky, and
    every room came out looking like Nebula; that was taken out (below,
    "Shapes as data").
  - **The shards fault, fixed 2026-12-01.** In the headset the nebula showed as
    flat angular shards (smooth on the PC). The cause was the noise's hash: it
    multiplied fractions and kept what was past the point, which the headset's
    chip does less exactly than a PC's. The hash in `NthplaceNebulaBake.shader`
    is now whole-number arithmetic, the same on every chip; seen smooth on the
    headset by screenshot. It reshuffled every nebula, so Deep Field was
    retuned (seed 42, cover 0.38, brightness 1.0). `NthplacePlanet.shader` still
    has the old kind of hash; its planets looked right on the headset. Never
    put a fraction-multiplying hash back in a shader that must match the PC.
  - `RoomPhoto`'s four views are 80 degrees tall and about 96 wide each, 90
    apart, so neighbouring views overlap a little and the joins between them
    in the picture are not seams in the sky.
- **Shapes as data (2026-12-02).** The user wants every room fresh, not the
  Nebula look (painted nebula, sun, ringed planet, glass floor) the room
  maker kept making. So the format grew forms an agent invents itself, still
  as data: `mesh` (`mesh.vertices` / `triangles` / `colors` / `smooth`, flat
  number lists because JsonUtility cannot read lists of lists; at most 2,000
  points and 4,000 triangles a layer), `tube` (`tube.path` of 2 to 64 points,
  centripetal Catmull-Rom, round or `ribbon`, `taper`, `closed`) and
  `terrain` (a polar disc of noise, `resolution` 8 to 64, `ridges`,
  `terraces`, `bowl`, height `colors`, `cliffColor`; size x/z up to 120), plus
  a `pattern` (stripes, checker, rings, noise, gradient) on any layer, baked
  into vertex colours. The file cap went from 64 to 256 KB.
  - Both sides count the same: `shapeTriangles` / `layerExtent` / `tubeCurve`
    in `rooms.ts` and `TrianglesEach` / `Extent` / `RoomShape.TubeCurve` in C#.
    A data shape is measured from its data (its `Extent`), not from `size`; a
    terrain's reach is measured as a disc. Change both sides together.
  - `RoomShape` can now carry a colour and a smooth normal per point
    (`colours`, `smooth`); `RoomBody.Layer` colours per corner. Named shapes
    are built exactly as before (the lattice check still matches).
  - A mesh or tube copy is placed by its own `[0, 0, 0]` (not stood on its
    base). It is tested against the user's column triangle by triangle when it
    does not move (or only turns about the upright line through the user),
    else by its extent; either way a copy that intrudes is left out whole. A
    terrain is never left out: it flattens itself near the user in
    `RoomShape.Land` and every point inside the column is clamped to the
    floor in `Layer`. A terrain may not drift or rotate.
  - Terrain and pattern noise (`RoomNoise`) use whole-number hashes only (the
    shards lesson); the land is normalised over its own min and max.
  - Patterns are per face (crisp) except noise, gradient and anything on a
    terrain, which are per point (on a terrain's slivers per-face bands came
    out as saw teeth).
  - The room maker's brief and FORMAT.md's "What makes a room beautiful" were
    rewritten: the painted sky is for deep space only, the examples show the
    file format only and must not be imitated, invent the look from the
    words. `roomstudio.test.mjs` checks the old wording is gone.
  - Examples using them (not built in, not shown to the room maker):
    `docs/room-examples/canyon-dusk.json`, `geode.json`, `ribbon-tide.json`,
    made by a small generator script, checked by `npm test` and
    `RoomSkyCheck`. Pictures: `body/Logs/photos/<id>.png` after `RoomPhoto`.
  - **Not seen in the headset yet.** Nobody has measured a 32,512-triangle
    terrain on the Quest (frame rate, or the build hitch: a layer is built in
    one frame, and a full terrain takes the most), nor tried a room maker
    with the new brief.
- Not built yet: agent tints and the calm zone (phase 5), the dashboard preview
  (6); naming a room when keeping it from the headset (it keeps the agent's
  name for it); removing a kept room from the headset (dashboard only);
  rebuilding only the changed parts of a draft;
  lowering a sound bed while an agent speaks. The frame-rate caps are still the
  plan's guesses: `docs/rooms-bench.md` has not been run.
