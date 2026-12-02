# The headset's interface (`body/Assets/Scripts/`)

Read the repository's own `CLAUDE.md` and `body/CLAUDE.md` first. This file is
the interface itself: how things are pointed at and pressed, the panels, the
controls, how teams are shown, the shapes.

## The headset interface: point and pinch

Everything can be done by aiming at a button and pinching; the keyboard is for
words. Nothing needs a remembered shortcut (the shortcuts below still work).
Point a finger at something to aim at it; with no finger pointing, looking aims.

- **`Pointer.cs`** is the one source of the aim (`Pointer.Origin`, `.Direction`,
  `.FromFinger`). Never aim with the camera directly. A pointing hand (index out,
  other three curled) replaces the gaze; the aim holds still through a pinch and
  0.5 s after the pose is lost, so either hand's pinch acts on what was pointed at.
  A faint line shows a finger's aim. Still gaze only: the unfolded shape menu's
  cells and what `Menus.cs` picks by looking.
- **`Ui.cs`** is the kit: `Ui.Button`, `Ui.Label`, `Ui.Panel`. The button aimed
  at is "hot" (a white dot shows the spot). `AgentSelector` owns the
  pinch, trigger, Ctrl+Space and Enter-with-nothing-typed, and offers each to
  `Ui.TryClick()` first, so a button wins over the agent behind it. A panel's
  background is a `UiBlocker`: buttons behind it cannot be pressed. Build new
  interface from this kit; do not hand-roll quads and text.
- **`Home.cs`** is the start screen. It opens by itself in an empty room, from the
  dock's Home button (F1), and when the guide is selected. *Start coding*: a grid
  of the PC's projects, then a box to type the goal, then One agent or A team,
  a Program row (Claude Code / Gemini / Kiro, sent as `kind` on `add_agent`;
  A team is greyed out with the reason for the other two, since the brain
  refuses a lead that is not Claude Code), then Start. Gemini and Kiro agents
  show the program first on the line under their terminal (`AgentOptions.cs`).
  The older Ctrl+T and command-list add dialogs (`AgentSelector.cs`,
  `Menus.cs`) still start Claude Code only. The agent is named after the project, selected when it appears,
  and sent the goal once it is ready (a lead only after its brief). *Learn the
  basics* is the tutorial (`Tutorial.cs`). *Ask the guide* brings the guide's
  terminal forward to talk to.
- **`HomeProjects.cs`** is Start coding's project menu: Pinned, In use, Recent,
  then All (by name or recent), in pages; each project shows its agent count and
  has Pin / Unpin (PlayerPrefs `nthplace.projects.pinned`); typing filters by name
  and Esc clears it.
- **`Notices.cs`** shows a card low in view, above the dock and to one side, when an agent finishes, hits an error or needs an answer: its name and what happened, the start of the last thing it said, what it did that turn, and Go / Dismiss. A card fades after about 8 seconds; one that needs an answer stays until answered or dismissed. At most three, newest at the bottom. None for the agent selected and in front, the guide, a team's workers unless a request of theirs is for the user, the snapshot on connecting, or events while Home or "While you were out" is open. "Notices: on or off" in the command list (PlayerPrefs `nthplace.notices.off`).
- **New project** (top of the headset's project menu, and beside Add agent on
  the dashboard): from a name alone the brain makes `<projects folder>/<name>`
  with git, a README and a first commit (`brain/src/newproject.ts`, checked by
  `npm test`). The folder is the `projectsFolder` setting, changeable only on the
  PC; unset, it is where most projects already are. Only a viewer may send
  `new_project`, never anything an agent writes; it never overwrites or deletes.
- **`Dock.cs`** is a row of buttons low in front: Home, Inbox (with a count),
  Board, Rooms, Recenter, Sound, Commands, Delta-flow. Rooms (F4) opens `Rooms/RoomsPanel.cs`,
  the room menu: a list of rooms on the left (five to a page), the picked
  room's name and description on the right with one "Go to this room" button,
  then "Make a new room" (type a few words, Enter; an agent on the PC writes
  the room around you; while one is being made the row is "Keep this room" and
  "Throw it away"), and below them "Watch a room being made" and "Your real
  room" (passthrough).
  Changing room takes two presses on purpose (the user asked for it to be
  harder to do by accident): picking only moves the highlight. F1 to F7 press them. Above it is a tab
  per agent with its state (orange when it needs an answer); pressing a tab, or
  F8 / F9, swings that agent round to the front (`AgentField.Face`) and selects it.
- Text set from the brain can hold Windows paths, so every TextMeshPro text has
  `parseCtrlCharacters = false`; without it `C:\new` breaks the line.
- **`AgentBar.cs`** puts Allow / Deny under any agent that is asking, and under
  the selected agent: Stop, Changes, Bigger, Smaller, Shape, Collapse / Expand,
  Steps / Words, Remove, one-press replies (Keep going, Run the tests, Explain
  it, Commit it), and Up / Down to scroll.
- **Reading view** (`ReadingView.cs`) is how a terminal shows a conversation by
  default: the agent's words bright, what the user typed as one dimmer "You:" line,
  each run of tools and thoughts between messages folded to one dim line ("12
  steps: edited 3 files, ran 2 commands; 9 allowed by rule, 1 by the lead"; notes
  that a step was cleared are only counted there), failed steps' titles and
  refusals in red, other system notes dim (those arriving mid-run follow its
  line), a blank line between turns,
  and "Now: ..." last while the agent works. Steps / Words under the selected agent
  (or "Show the steps or just the words") switches to the raw terminal, remembered
  per agent name (`nthplace.steps.<name>`). `ReadingView.Fold` is a pure function from
  the entries to lines; it guesses what a step did from its title, because tool
  entries carry no kind. Colour is painted on the letters (`OnPreRenderText`), so
  rich text stays off: never switch it on for agent text.
- **`ViewPanel`** (inbox, package, board, changes, command list) has a row of
  buttons too; `Menus.PanelButtons` says which for each.
- **`ReviewQueue.cs`** is the review queue: what waits for the user, one card
  at a time (a request; each worker's part of a package with two summary lines,
  file counts, the last test result and risk flags; then the package, with
  Approve and merge / Send back with typed words / Reject). The brain builds the
  cards (`brain/CLAUDE.md`, the review queue). Answering a card brings the next;
  for 0.6 s after the card under the buttons changes, presses are dropped, so a
  pinch already on its way cannot answer a different card. On a brain from
  before the queue it gets no answer and opens the older inbox instead.
  It opens from the dock's Inbox button (F2) and from "Review what is waiting"
  in the command list ("card" finds it). Seen in the headset through pictures
  on 2026-12-01: all three kinds of card draw, the screen clears the dock, and
  the right arrow steps through them (adb keyevent 22). **Not tried by anyone:
  pinching its buttons, typing a note to send a package back, the "All of it"
  pages.** The pictures are taken with the headset lying down, so the panel is
  tilted in them; do not read the tilt as a layout fault.
  To look at it: `node brain/test/fakebrain.mjs --agents 3`, then
  `cmd=approval&agent=web`, `cmd=add&name=lead`, `cmd=package&agent=lead`,
  and F2 (keyevent 132).
- **Delta-flow** (`Flow/FlowMap.cs`, the dock's eighth button, and "Delta-flow"
  in the command list) shows a map of how data moves through a system, room-sized:
  it wraps round the user on a curved wall 2.2 m away, with the story and the
  buttons on a flat desk low in front. Points are coloured by who is
  responsible, dots travel along the pipes, and the story is walked with
  Next / Back; pinching a point's label says what it is and which files or
  source it comes from. A point marked + opens a closer map (pinch it again
  to step inside; Step out, the down arrow or Esc goes back up). A map is data (`Resources/Flows/*.json`); the
  format, what is built and what is next are in `docs/delta-flow.md`.
  `FlowScene.cs` draws a map and is shared with `Editor/FlowPhoto.cs`, which
  takes pictures of every map on the PC (`FlowPhoto.Run`, like
  `RoomPhoto.Run`; pictures in `body/Logs/photos/flow-*.png`). After changing
  a map or the drawing, run it and look: labels landing on each other is the
  usual fault, fixed by moving a point or its `side`. It takes the keyboard
  while open (arrows step, Esc closes). Over adb: F7, type `delta`, Enter
  opens it; keyevent 22 / 21 step, 19 changes map, 20 steps out, 111 steps
  out or closes. The first version (a flat board) was installed on
  2026-12-02; **the room-sized one has never been seen in a headset**: size,
  legibility, how far the head must turn and pinching the labels are
  unchecked.
- **`Away.cs`** is "While you were out". The headset is worn in short spells: it
  comes off for a break. Put back on after two minutes or more (or the app
  started again), this screen opens first: what needs the user, what went
  wrong, what finished, what is still working. A line pressed goes to that
  agent. F11 or "While you were out" in the command list opens it by hand. With
  nothing to tell it only says "Welcome back" in a line. The brain writes the
  report (`brain/src/away.ts`, report kind `away`, checked by `npm test`), and
  the dashboard shows the same thing when its tab comes back from the
  background, or from its Catch up button. Design for this: nothing may assume
  the user watched it happen.
- The guide is a small bare shape docked beside Home. A team's workers are small
  bare shapes circling their lead's shape; one that is selected or needs an
  answer comes forward with its terminal. Neither takes a place in the arc
  (`AgentField.Relayout`).

## Controls in the headset (`body/Assets/Scripts/AgentSelector.cs`)

- Point a finger at an agent, or with no finger pointing look at it: it highlights.
  Enter with nothing typed, Ctrl+Space, a pinch or the controller trigger: select it.
  Where the shortcuts below say "looked-at", resizing, scrolling and Ctrl+Home follow
  a pointing finger too.
- A pinch presses a button at once (as the trigger does). On an agent it selects when
  you let go; held longer than 1.5 s, letting go does nothing.
- Pinch while aiming at an agent and move your hand: move it. A move never selects.
  A pinch that starts on a button never moves anything.
- Both hands pinched for a second: recenter. The pinch is detected only in `Hands.cs`
  (limits at the top); ask `Hands.Tapped`, never read the fingers again.
- Tab / Shift+Tab: select next / previous. Esc: clear typed text, then deselect.
- PgUp / PgDn / mouse wheel: scroll the output. End: back to the newest.
- Ctrl+= / Ctrl+-: make the selected (or looked-at) agent's terminal larger / smaller.
  Ctrl+0: back to automatic. Remembered per agent name. Terminals size themselves to
  fill the gap to their neighbours (`AgentField.AutoScale`).
- Ctrl+arrows: stretch that terminal (Right/Left wider/narrower, Up/Down taller/shorter).
  Ctrl+L flips it between wide and tall. Ctrl+0 also resets the shape. The text keeps its
  size, so a tall terminal shows more lines (`TerminalShape.cs`, `AgentView.SetSize`).
- No status strip. A line that followed the head with every agent's state
  (`Hud.cs`, Ctrl+H) was removed on 2026-12-02 at the user's request: he wants
  nothing fixed in his view. The dock's agent tabs show the same states, fixed
  in the room. Do not add interface that follows the head; the exceptions are
  things that appear for a moment (notice cards, the dock's "Bring everything
  here" when the dock is out of sight) and the F10 frame-rate readout, off by
  default.
- Ctrl+W, the Collapse / Expand button, or "Collapse or expand this agent": put away
  or bring back the selected (or looked-at) agent's terminal; the agent keeps running,
  and its shape stays with its name under it. Collapsing lets go of the selection so it
  shows at once. Remembered per agent name. A collapsed terminal shows itself while its
  agent is selected or waiting for an approval, and aiming at the bare shape selects it
  (`TerminalSwitch.cs`, which is the one switch). On a lead it collapses its team.
- Ctrl+Delete, then Ctrl+Delete again: remove that agent; its conversation ends.
- Ctrl+D: switch between Void and Desk (passthrough). Remembered between runs.
- Ctrl+P: forget the paired PC and look for one again.
- Ctrl+T: add an agent (type name=folder; a name alone reuses the selected agent's folder).
- Ctrl+] / Ctrl+[: next / previous model for the selected (or looked-at) agent. Ctrl+E:
  next effort level (Shift: previous). Ctrl+F: fast mode. The model and effort show
  under each terminal (`AgentOptions.cs`). The same line ends with the cache
  timer: the conversation's size and how many minutes it stays stored ("300k, 42
  min left"), or "COLD: fresh start first" once a large one has run out, when the
  next prompt would store all of it again (`brain/CLAUDE.md`, the cache timer).
- **The cache gauge** (`CacheGauge.cs`, the user's idea) is a small turning shape at the
  left end of that line: the higher its dimension, the warmer the agent's stored
  conversation. 5D with more than two thirds of its time left (or while working), 4D
  down to a third, 3D for the last third, and a flat, still, dim 2D square when cold.
  It turns more slowly as it cools. It is not the agent's own shape, whose dimension
  is rank. `GaugePhoto.Run` (an editor command, like `RoomPhoto.Run`) draws the four
  shapes to `body/Logs/photos/cache-gauge.png`; `docs/screens/15-cache-gauge.png`.
- Type, then Enter: send a prompt to the selected agent.
- Ctrl+Y / Ctrl+N: answer its pending approval yes / no. Ctrl+.: stop its turn.
- Looking never changes the selection, so typing cannot land on the wrong agent.
- The Unity window must have keyboard focus for typing to reach it.

## How teams are shown

The brain's side of teams is in `brain/CLAUDE.md`.

- The headset shows several teams at once. The `team` message's `teams` lists them
  all (`lead` / `workers` are then only the team an event is about); a brain that
  sends no `teams` has at most one, from `lead` / `workers`. `TeamLinks.cs` holds
  the list: ask it `IsLead`, `IsWorker`, `LeadOf(worker)`, `WorkersOf(lead)`.
- In the headset, rank is the number of dimensions of an agent's shape
  (`Tesseract.SetDimension`): every lead is a 5D cube, its workers are 3D cubes, an
  agent on its own stays 4D. Workers circle their own lead's shape as small bare
  shapes (`TeamLinks.cs`); one that is selected or needs an answer comes forward
  by its lead with its terminal, and a worker placed by hand stays put (unless the
  team is collapsed). A line joins each lead to its workers; a dot travels along it
  when a task is handed out, and it flashes green or red when a request is cleared
  or refused.
- Team and Collapse under a lead act on that lead's team. The command-list entries
  act on the selected agent's team, or the only team; with several and none
  selected they say "Select a lead first".
- **Team view** (a lead's Team button, or "Show or hide the whole team" in the
  command list; off by default, remembered per lead as `nthplace.team.view.<name>`)
  brings that team's workers forward with their terminals: up to four in a curved
  row beside and below the lead, the fifth and sixth above. Hand-placed workers
  stay put. The layout is `TeamLinks.Spread`.
- **Collapse** (a lead's Collapse / Expand button, or "Collapse or expand this
  team") is Team view's opposite: that team becomes one compact object. The lead's
  terminal and the workers' are put away, every worker (hand-placed ones too;
  their saved place is kept for Expand) circles the lead's shape closely, and a
  label under it, a button that expands, gives the project and "3 workers, 1
  working", orange with "needs you" when anything in that team or its package is
  waiting. Selecting the lead shows its terminal (the label moves above the shape)
  without expanding. A worker that is selected or asking comes forward beside the
  team; each has a dock tab, and none can be moved by hand while folded. Agents
  glide between layouts over 0.4 s (`TeamLinks.Ease`; `TeamLinks` runs after
  `Hands` so it can override saved places). Remembered per lead
  (`nthplace.team.collapsed.<name>`).
- "Collapse everything but this" (`ProjectGroups.cs`) hides every terminal outside
  the selected agent's project (its `home`, else `cwd`; a team counts as its own
  lead's) and folds every team outside it; any can be expanded by hand meanwhile.
  Running it again restores each team's settings and which agents were collapsed.
  It lasts only while the app runs.
- In the arc (`ArcPlan.cs`) each lead's slot is as wide as its own cluster is
  shown, and solo agents on a lead's project stand beside that lead (the first by
  name if two share it). Past 330 degrees, places, terminals and clusters are all
  squeezed by the same factor (`ArcPlan.Squeeze`), so clusters never overlap.
- Packages: the headset keeps the latest from each lead. With more than one waiting
  it lists them, and each is opened, approved or rejected alone (`Menus.cs`); the
  Inbox count counts each. A package replaced while being read is never swapped in
  under the Approve button. Losing the connection drops the open ones; the brain
  sends what it still holds on reconnecting.

## Shapes

Each agent's body (`body/Assets/Scripts/Tesseract.cs`) has a family as well as a
dimension. Dimension still shows rank. The families are Cube, Cross (orthoplex) and
Simplex in 3, 4 or 5 dimensions, and the 24-cell and Hopf fibres in 4D only (a lead
or worker with one of those shows a cube). An agent's family comes from a hash of
its name until the user presses Shape under it; the choice is remembered per agent
name. The corners and lines are in `ShapeFamilies.cs`; their distance from the
centre keeps every shadow within `Tesseract.Reach`.
