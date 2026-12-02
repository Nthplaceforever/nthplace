# Delta-flow

The user's words (2026-12-02): "Visually see where data is going, which agent
is responsible for which point, and make changes accordingly. One feature."
It is meant to be the thing that makes the headset worth wearing: a picture
of a system that cannot be read on paper.

The plan is three verbs, in this order:

1. **See.** A map of one system: where data comes in, where it flows, where
   it is kept, where it went wrong. *Built: the famous-event maps below.*
2. **Know.** Each point shows who is responsible. On the famous-event maps
   that is a company or a part of a system. On a map of the user's own
   project it will be the agent that works on that part. *The owner field and
   its colours are built; nothing yet puts agents on a map.*
3. **Change.** Point at a spot, pinch, type what should change; the request
   goes to the agent that owns the spot. *Not built.*

The user asked for a famous event first, as the piece that gets attention,
then his own repository. His picks: CrowdStrike, Knight Capital, the Linux
kernel, how a text message is sent.

## What the user decided (2026-12-02, after the first version)

- The step-by-step story is the right way in.
- **Room-sized**: he stands inside the map; it is not a board in front of him.
- No more famous events for now. The next map is **Nthplace itself**.
- **Data only** first (where data comes in, moves, is kept). Once the points
  exist, opening the code from a point comes next.
- A change typed at a point goes **straight to the agent responsible for that
  point**, not through the lead.
- The map **redraws itself when the code changes**.
- **Levels**: a point opens a closer map of itself.

## What is built (2026-12-02)

- The format (below), read by the headset (`body/Assets/Scripts/Flow/FlowFile.cs`)
  and checked on the PC (`brain/src/flows.ts`, `npm test`).
- The drawing (`Flow/FlowScene.cs`), room-sized: the points and pipes are on a
  curved wall 2.2 m from the user that reaches 80 degrees to each side, from
  just below eye height to 1.1 m above it, standing in from the wall by up to
  80 cm. The map is laid out flat and then bent round the user (`Bend`), so
  the layout code knows nothing about the curve. Dots travel along the pipes
  that are lit. Everything that is read (the map's name, the owners' colours,
  the story, the buttons) is on a flat desk low in front, leaning back.
- The screen (`Flow/FlowMap.cs`): opens from the dock's **Delta-flow** button
  and from "Delta-flow" in the command list. Next / Back walk the story,
  Whole map lights everything, Another map changes map, pinching a point's
  label shows what it is and which files or source it comes from. A point
  marked **+** opens a closer map: pinch it once to read, again to step
  inside; **Step out** goes back up. Right and left arrows step, up arrow
  changes map, down arrow or Esc steps out, Esc at the top closes.
- The maps the app carries, `body/Assets/Resources/Flows/`:
  `crowdstrike-2024.json`, `knight-2012.json`, and `nthplace.json` with the
  closer maps it opens (`nthplace-*.json`): Nthplace's own data flow, written
  by an agent from the code on 2026-12-02 as a trial of the map maker's job.
  A map that another map opens is not offered by Another map.
- Pictures with no headset: `Nthplace.EditorTools.FlowPhoto.Run` (the same
  command line as `RoomPhoto.Run`) writes
  `body/Logs/photos/flow-<id>-whole|step|eyes|desk.png`: the whole wall from
  behind and above the user (twice), what the eyes see straight ahead, and
  the desk with one point picked.

**Nobody has seen the room-sized version in a headset.** The first version (a
2 m board) was installed on 2026-12-02. The PC pictures of this one look
right; size, legibility, how far the head must turn and pinching the labels
are unknown until a build is installed (`node tools/push.mjs`, the user's
word first).

Not built: the brain serving maps, a dashboard view, the map maker as an
agent of the brain, redrawing when the code changes, agents shown on a map,
opening the code from a point, the "change" verb.

## The format

One JSON file, format 1. Text is plain letters, digits and punctuation only
(the headset's font has nothing else: no accents, long dashes or curly
quotes).

```
{
  "format": 1,
  "id": "small-letters-and-hyphens",        the file is <id>.json
  "name": "Shown at the top",
  "summary": "Shown under the whole map, 420 characters at most.",
  "sources": [ { "id": "rca", "title": "Who, what, date", "url": "https://..." } ],
  "nodes": [
    { "id": "interp", "label": "Content Interpreter",      28 characters at most
      "kind": "step",                                      source, step, check, store, fault, outcome
      "owner": "Falcon sensor",                            who is responsible; six owners at most
      "at": [0.22, 0.56, 0.8],                             where, in the box (below)
      "note": "Read when the point is picked.",
      "cite": "rca",                                       a source's id
      "side": "below",                                     optional: label above or below
      "files": ["brain/src/rules.ts"],                     optional: the project's files or folders this point stands for
      "inside": "nthplace-approvals" }                     optional: the id of a closer map of this point
  ],
  "links": [ { "from": "interp", "to": "read21", "label": "asks for input 21", "kind": "fault" } ],
  "steps": [
    { "title": "The read past the end", "time": "04:09 UTC", "cite": "rca",
      "text": "Shown under the map while this step is lit.",
      "nodes": ["ipc", "interp", "read21"],
      "links": ["ipc>interp", "interp>read21"] }           each written from>to
  ]
}
```

- **The box.** `at` is `[x, y, z]`: x from -1 (left) to 1 (right), y from 0
  (bottom) to 1 (top), z from 0 (on the board) to 1 (nearest the viewer). It
  is not metres; the drawing decides the size. Top to bottom is the way the
  story should run: sources high, the outcome fanning out along the bottom
  (the delta).
- **Kinds** are shapes: source an octahedron, step a cube, check a diamond,
  store a low round pool, fault a red spiked shape, outcome a ball. A link of
  kind `fault` is red.
- **Owner** gives the colour (in order of first appearance) and is written
  under the label.
- **A lit link needs both its ends lit** in the same step.
- Two points closer than 0.18 sideways and 0.12 up are refused: their labels
  would lie on each other. A label is about 0.3 wide at most, so leave 0.35
  between neighbours in a row, and 0.2 between rows.
- A label goes under its point, or over it when more pipes leave downward;
  `side` overrides that when the choice lands it on something.
- **Files** (a map of a project): up to 8 paths from the project's own folder,
  with forward slashes. They are the evidence for the point, shown when it is
  picked, and what will tie a point to the agent working on those files.
- **Levels**: `inside` names another map. `checkFlowLevels` (in `flows.ts`)
  checks a set of maps together: every `inside` must name a map that is
  there, and stepping in must never lead back to the same map.
- Caps: 40 points, 80 links, 30 steps, 12 sources. Keep a step's text under
  400 characters; it has three lines.
- The wall is much wider than it is tall (about 6 m by 1.2 m), so a map has
  room sideways: use the whole of x and five or six rows.

## Maps of real events: where each fact comes from

A map of something that happened is checked with `sourced: true`: every point
and every step names a source. They are written from the published reports,
never from memory. The two maps were written from fact sheets gathered by
reading the sources on 2026-12-02:

- **CrowdStrike**: CrowdStrike's root cause analysis (6 Aug 2024, read in
  full), its preliminary review and technical-details post, its remediation
  hub, Microsoft's post of 20 Jul 2024 and its support article, and one news
  report for the sectors hit.
- **Knight Capital**: the SEC's order of 16 Oct 2013 (read in full), and
  Knight's own press releases of 2 and 6 Aug 2012.

Things often said that the sources do not support, kept out on purpose:

- CrowdStrike: "a file full of zeros" (CrowdStrike says null bytes were not
  the cause); "a null pointer" (the code checked for null, then read an
  invalid address past the end of a list); "a bad driver update" (the file
  was settings; the code with the fault had shipped in February); "boot-start
  driver" as the stated reason for the restart loop (the report says only
  that the driver loads early in system start, and the map says so); any
  worldwide cost (the well-known $5.4 billion is one firm's model of US
  Fortune 500 losses). The 8.5 million is Microsoft's estimate.
- Knight: "$440 million" is Knight's own next-day figure, the SEC says over
  $460 million; "test code was released" (Power Peg was old production code);
  "4 million orders" (4 million executions); a stop time of 10:15 or a "kill
  switch" (the order gives neither); "one server caused it" (the rollback
  made all eight do it); "Knight went bankrupt" (it was rescued, then
  merged). The order never says what Power Peg was for.

## Next (the plan agreed on 2026-12-02)

It copies the room maker (`brain/src/roomstudio.ts`), which already works: an
agent writes one file, the brain checks it, the headset draws it live.

1. The user looks at the room-sized maps in the headset and says what is
   wrong with them.
2. **The map maker in the brain.** An agent reads a project in its own copy
   and writes the maps (a top map and the closer ones) into a `flows` folder;
   the brain checks each with `checkFlowText` and the set with
   `checkFlowLevels`, tells the agent what was refused, and sends good maps
   to the viewers. The brief given to the agent that wrote the Nthplace maps
   is the first draft of its instructions.
3. **Redraw when the code changes.** The brain watches the project's files; a
   point whose `files` changed since the map was written turns grey, and the
   map maker is asked to redraw those points.
4. **Agents on the map.** The brain already knows which files each agent has
   written (`brain/src/report.ts`); an agent's marker sits on the point that
   names those files.
5. **Open the code** from a point: its files, readable in the headset.
6. **Change.** Pinch a point, type; the words go to the agent on that point,
   with the point's files named.
7. More famous events (the Linux kernel, a text message) when he asks again.
8. He wants the other models in on it, with Claude in charge: try Claude,
   Gemini and Kiro on the same three small jobs (write a map of a project,
   check a map against the code, lay a map out so nothing overlaps) and give
   each job to whichever does it best. Gemini and Kiro cannot be workers
   under a lead yet (`brain/CLAUDE.md`), so this needs brain work first.
