# Nthplace brain protocol (version 1)

This is the contract between the brain and anything that displays it: the web
dashboard today, the headset app later. The TypeScript types live in
`brain/src/protocol.ts`. Change both together.

## Connecting

- WebSocket at `ws://127.0.0.1:4477/ws` (the port can be changed with `--port`).
- Every message is one JSON object in one text frame.
- By default the brain only listens on `127.0.0.1`. It rejects connections
  whose `Host` header is not `127.0.0.1:<port>` or `localhost:<port>`, and
  browser connections whose `Origin` is not the dashboard itself. A native
  client on the same machine that sends no `Origin` header is accepted.
- Started with `--lan`, the brain also accepts a viewer on the local network at
  `ws://<pc-address>:4477/ws` that presents the brain's secret in an
  `X-Nthplace-Token` header (or a `token` query parameter). The secret is kept
  in `~/.nthplace/config.json`. A network connection is refused without it, if
  it carries an `Origin` header (so never from a browser), and after 8 wrong
  secrets from one address for 10 minutes. The dashboard page is never served
  over the network.
- A headset gets the secret by pairing, with nothing typed in the headset:
  1. **Find.** It sends the text `NTHPLACE_DISCOVER` as a UDP broadcast to port
     4477. The brain answers `{"nthplace":1,"port":4477,"name":"<pc name>"}`.
  2. **Ask.** It opens `ws://<pc-address>:4477/pair` and sends
     `{"type":"pair_request","device":"Quest 3","number":"4821"}`, where
     `number` is four digits it made up and shows to the user.
  3. **Approve.** Viewers on the PC receive
     `{"type":"pair_request","id":"...","device":"Quest 3","number":"4821","address":"..."}`
     and the user compares the number and answers with
     `{"type":"pair_answer","id":"...","allow":true}`. Only a viewer on the PC
     itself may answer. `{"type":"pair_closed","id":"..."}` tells viewers the
     request is over.
  4. **Result.** The headset receives
     `{"type":"pair_result","ok":true,"token":"<secret>"}`, or `ok:false` with a
     `reason`. A request nobody answers ends after two minutes.
- The network link is not encrypted. It is meant for a home network; do not use
  `--lan` on a network you do not control.
- Any number of viewers may connect. All of them see the same state.

## Agent states

| State | Meaning |
|---|---|
| `idle` | Ready, nothing to show. Also the state after you stop a turn. |
| `working` | Starting up, or running a prompt. |
| `needs_approval` | Blocked until the user answers at least one approval. |
| `error` | The agent process died, or the last prompt failed. `detail` says why. |
| `done` | The last prompt finished normally. Ready for another prompt. |

Prompts are accepted in `idle`, `done`, and in `error` if the process is still
running.

## Brain to viewer

### `snapshot`

Sent right after a viewer connects, and again to every viewer whenever an agent
is added or removed. It holds everything needed to draw the current scene. On
receiving one, a viewer throws away what it had and rebuilds from the snapshot.

```json
{
  "type": "snapshot",
  "protocol": 1,
  "agents": [
    {
      "name": "backend",
      "kind": "claude",
      "cwd": "C:\\code\\api",
      "state": "idle",
      "detail": null,
      "approvals": [],
      "output": [{ "id": 1, "kind": "user", "text": "hello" }],
      "options": [
        {
          "id": "model", "name": "Model", "value": "default", "label": "Account default",
          "choices": [
            { "value": "default", "name": "Default (recommended)", "description": "Opus 5.5" },
            { "value": "sonnet", "name": "Sonnet 5.5", "description": "Most efficient for simpler tasks" }
          ]
        }
      ]
    }
  ]
}
```

`options` is what the user can choose for that agent's session; see `options`
below. It is empty until the agent has started.

### `state`

Sent once per state change, and also whenever the list of pending approvals
changes. `approvals` is always the full current list for that agent.

```json
{
  "type": "state",
  "agent": "frontend",
  "state": "needs_approval",
  "detail": null,
  "approvals": [
    {
      "id": "a1",
      "toolCallId": "toolu_01...",
      "title": "Write page.txt",
      "toolKind": "edit",
      "input": "{\n  \"file_path\": \"...\",\n  \"content\": \"hello\"\n}",
      "options": [
        { "optionId": "allow-once", "name": "Yes", "kind": "allow_once" },
        { "optionId": "reject", "name": "No", "kind": "reject_once" }
      ]
    }
  ],
  "ts": 1795902976901
}
```

- `detail`: short human-readable note, or `null`.
- `ts`: milliseconds since the Unix epoch.
- `input`: a text preview of what the tool wants to do (cut off at 2000
  characters), or `null`.
- `options[].kind` is one of `allow_once`, `reject_once`, `reject_always`.
  The brain never passes on an agent's "allow always" option, because that
  would let later requests skip the user.

### `output`

Live output. Each agent has a list of entries; each entry has a numeric
`entryId` that only grows.

```json
{ "type": "output", "agent": "backend", "entryId": 7, "kind": "agent", "text": "Tide pools " }
```

Rule for applying it: find the entry with that `entryId`, or create it at the
end of the list. Then:

- if `text` is present, **append** it to the entry's text (text streams in chunks);
- if `title` is present, **replace** the entry's title;
- if `status` is present, **replace** the entry's status.

| `kind` | What it is | Fields used |
|---|---|---|
| `user` | A prompt the user sent | `text` |
| `agent` | The agent's reply | `text` |
| `thought` | The agent's reasoning | `text` |
| `tool` | One tool call | `title`, `status` (`pending`, `in_progress`, `completed`, `failed`) |
| `system` | A note from the brain itself | `text` |

The brain keeps the last 500 entries per agent for snapshots.

It also saves them, with the id of the agent's session, in
`~/.nthplace/sessions/<agent>.json`. When the brain starts an agent again it
loads them and asks the agent to pick up that session, so the agent remembers
the conversation; entry ids carry on from where they were. A `system` entry
says whether the agent remembers what is above it or had to start a new
conversation. A turn that was running when the brain stopped is lost. Removing
an agent deletes its file.

### `options`

Sent when an agent has started and whenever one of its options changes. It is
always that agent's full list, in the same shape as `options` in a `snapshot`.

```json
{
  "type": "options",
  "agent": "backend",
  "options": [
    { "id": "effort", "name": "Effort", "value": "high", "label": "High",
      "choices": [{ "value": "low", "name": "Low", "description": "" }, { "value": "high", "name": "High", "description": "" }] }
  ]
}
```

- `value` is the current choice and `label` is the text to show for it.
- The value `default` means whatever the user's account runs by default. Do not
  show the description the agent gives for it: it was seen naming the wrong
  model. A session picked up after a restart reports the model it really used.
- A viewer can draw a control from this alone. Which options exist, and their
  choices, come from the agent and differ by model: fast mode, for instance, is
  only listed for models that have it.
- For Claude the brain passes on `model`, `effort` and `fast`. It never passes
  on the agent's permission mode, so no viewer can switch off always-ask.
- What the user chose is kept per agent in `~/.nthplace/config.json` and put back
  when the brain starts that agent again. Until the user chooses, an agent runs
  on the default of the user's own account.

### `settings`

Sent right after the first `snapshot`, and again to every viewer whenever a
setting changes. It is always the full list. These are the settings all viewers
share (layout, terminal size, volume); what belongs to one device, such as Void
or Desk mode, stays on that device.

```json
{
  "type": "settings",
  "settings": [
    { "key": "distance", "group": "Layout", "label": "Distance to the agents",
      "unit": "m", "min": 0.8, "max": 2.5, "step": 0.05, "value": 1.3 }
  ]
}
```

The message also has `texts`, the shared settings that are words:

```json
"texts": [
  { "key": "projectsFolder", "group": "Projects", "label": "Folder for new projects",
    "hint": "empty: where most of your projects are", "value": "" }
]
```

| `key` | Meaning |
|---|---|
| `projectsFolder` | The folder `new_project` makes projects in, as a full path. Empty: the folder that holds the most of the projects the brain finds, or `<home>/Projects` if it finds none. |

Every setting in `settings` is a number with a range. A viewer can draw its controls from
this list alone, so it shows settings it has never heard of; acting on one
needs code that knows the `key`. The list is defined in
`brain/src/settings.ts` and the values are kept in `~/.nthplace/config.json`.

| `key` | Meaning |
|---|---|
| `distance` | How far the agents sit from the user, in metres. |
| `height` | Height of the centre of the terminals above the floor, in metres. |
| `spread` | Angle between neighbouring agents, in degrees. |
| `terminalSize` | Size of every terminal, as a percentage of the normal size. |
| `selectedSize` | Size of the selected terminal, as a percentage of the others. |
| `hoverAngle` | How close to an agent the user must look to highlight it, in degrees. |
| `volume` | Volume of the sound cues, 0 to 100. |

### `speech`

Something to hear, sent when an agent needs approval, finishes or fails. A
viewer plays it from where that agent is. `audio` is raw 16-bit little-endian
samples in base64, at `rate` samples per second with `channels` channels (1 or
2), so no file decoder is needed. `text` is what is being said, and `event` is
`needs_approval`, `done` or `error`. Viewers that cannot play sound ignore it.

```json
{ "type": "speech", "agent": "backend", "event": "done", "text": "backend is done.", "rate": 16000, "channels": 1, "audio": "AAAB..." }
```

The audio is the user's own file when one exists at
`~/.nthplace/sounds/<agent>/<event>.wav` or `~/.nthplace/sounds/<event>.wav`
(16-bit PCM WAV, at most 30 seconds), and otherwise a sentence spoken with the
voices built into Windows. Start the brain with `--quiet` to turn it off.

### `team`

Who leads and who works for whom. There can be several leads, each with its own
team. A worker belongs to the lead that created it and to no other, whatever
repository it works in. `teams` is the full list of every team each time, in the
order the leads were made, and is empty when there is no lead.

`lead` and `workers` repeat one of those teams, for a viewer that knows only
one: with `event`, the team the event concerns; otherwise the first team
(`""` and `[]` when there is none). A viewer that can show several uses `teams`.

With `event` the message also reports something that just happened, for a viewer
to show: `task` (`from`, `to`, `text`), `cleared` or `refused` (`agent`, `by`,
`text`).

```json
{ "type": "team", "lead": "web", "workers": ["css"],
  "teams": [ { "lead": "boss", "workers": ["a", "b"] }, { "lead": "web", "workers": ["css"] } ],
  "event": "task", "from": "web", "to": "css", "text": "Make the header sticky" }
```

It is sent on connect, after every `snapshot`, when a team changes and with each
event. When a lead stops being one, its workers stay as ordinary agents in their
copies, and an `error` message to every viewer says so.

### `package`

Everything one lead wants done that needs the user, for one answer. `state` is
`waiting`, `working`, `done`, `failed` or `rejected`; `result` says what happened.

Each lead may have one waiting package, so several can be waiting at once; keep
them apart by `id`. Every package that is waiting or being carried out is sent on
connect and after every `snapshot`, waiting ones last. A lead's newer package
replaces its waiting one, which is sent once more as `rejected` with a `result`
saying so; so is the waiting package of a lead that stops being one. Two
packages may touch the same repository: the second one approved merges on top of
the first, and a conflict stops it. While one package is being carried out,
approving another for the same repository gets an `error`, and it stays waiting.

```json
{
  "type": "package",
  "package": {
    "id": "p3", "lead": "boss", "notes": "Added a.txt and b.txt ...",
    "merges": [{ "worker": "a", "branch": "agent/a", "commits": ["0f4d4a0 a: add a.txt"], "files": ["a.txt"] }],
    "commands": [], "state": "waiting", "result": ""
  }
}
```

### `error`

Sent only to the viewer whose message could not be carried out.

```json
{ "type": "error", "message": "backend is busy", "agent": "backend" }
```

## Viewer to brain

### `prompt`

```json
{ "type": "prompt", "agent": "backend", "text": "Add a health check endpoint" }
```

### `approval`

Answers one pending approval. `optionId` must be one of the options the brain
listed for that approval.

```json
{ "type": "approval", "agent": "frontend", "approvalId": "a1", "optionId": "allow-once" }
```

### `cancel`

Stops the agent's current turn. Pending approvals for it are withdrawn and the
agent goes to `idle` with `detail: "cancelled"`.

```json
{ "type": "cancel", "agent": "backend" }
```

### `add_agent`

Starts a new agent in a folder. `name` is 1-32 letters, digits, `-` or `_`, and
must not be in use. `cwd` must be an existing folder. On success every viewer
gets a new `snapshot`; on failure the sender gets an `error`.

```json
{ "type": "add_agent", "name": "frontend", "cwd": "C:\\code\\web" }
```

`kind` (optional) picks the agent program: `claude` (Claude Code, the default),
`gemini` (Gemini CLI) or `kiro` (Kiro, which can run Amazon's Ergo model). The
same value comes back as `kind` in the agent's `snapshot` entry. The program
must be installed and signed in on the PC. Until a program has passed the live
safety check (`brain/src/kinds.ts`), the brain refuses it unless started with
`--try-agents`. A lead must be `claude` for now.

```json
{ "type": "add_agent", "name": "ergo1", "cwd": "C:\\code\\web", "kind": "kiro" }
```

### `remove_agent`

Ends an agent's session and removes it. Every viewer gets a new `snapshot`.

```json
{ "type": "remove_agent", "agent": "frontend" }
```

### `set_option`

Changes one option of one agent, for example its model. `id` and `value` must
come from that agent's `options`. On success every viewer gets `options` and a
`system` line in the agent's output, and the choice is saved. It is refused
with an `error` while the agent is working or waiting for an approval.

```json
{ "type": "set_option", "agent": "backend", "id": "model", "value": "sonnet" }
```

### `set_setting`

Changes one shared setting. The brain clamps the value to the setting's range,
rounds it to its step, saves it, and sends `settings` to every viewer. An
unknown `key` or a value that is not a number gets an `error`.

```json
{ "type": "set_setting", "key": "distance", "value": 1.6 }
```

A setting listed in `texts` takes a string instead, `""` to unset it. Because
it says where on the PC the brain writes, it is accepted only from a viewer on
this PC (the dashboard); others get an `error`.

### `reset_settings`

Puts every number setting back to its default (the ones in `texts` are left as
they are). Every viewer gets `settings`.

```json
{ "type": "reset_settings" }
```

### `new_project`

Makes a new, empty project: the folder `<projects folder>/<name>`, a git
repository in it, a one-line `README.md` and a first commit. The projects folder
is created if it does not exist yet.

```json
{ "type": "new_project", "name": "star map" }
```

`name` must match `^[A-Za-z0-9][A-Za-z0-9 _-]{0,39}$`, not end with a space or a
dot, and not be a name Windows reserves (`CON`, `NUL`, `COM1` and so on). The
result must be a direct child of the projects folder, outside Nthplace's own
folder, and nothing may be there already. Nothing is ever overwritten or
deleted; if git fails half way the folder is left as it is.

Only a viewer can ask. No agent, the guide included, can cause it by anything it
writes.

The answer is a `project` message, sent only to the viewer that asked. On
success `path` is the new folder, and it is listed first in the `folders` report
(until the brain restarts). Otherwise `ok` is false and `message` says why in
plain words.

```json
{ "type": "project", "ok": true, "name": "star map", "path": "C:\\Users\\you\\Projects\\star map", "message": "" }
```

A `report` request with `"kind": "projects_folder"` returns, as its `text`, the
folder a new project would be made in.

### `guide`

Brings back the guide, the agent that helps the user choose a project and start
agents, after it was removed. Does nothing if there is one.

```json
{ "type": "guide" }
```

A `report` request with `"kind": "folders"` returns the projects on the PC, one
per line as name, path and a note, separated by tabs.

A `report` request with `"kind": "away"` and `"away_seconds": 840` returns what
changed in that many seconds, for a viewer to show when the user comes back
("While you were out"). One row per line, fields separated by tabs, most urgent
first:

```
away      <empty>  14 min   1 needs you, 1 finished, 1 still working   <empty>
needs     api      Asks to: Write login.ts     add a login route       <empty>
failed    docs     stopped: out of memory      build the docs site     5 min
finished  web      Done. The header stays...   Asked: make it sticky   8 min
working   search   index the product pages     reading files           12 min
```

The first line is the summary: how long, then the counts as a sentence. Each
other line is section, agent, what happened, a second line of detail, and how
long ago (for `working`: how long the turn has run). `needs` and `working` are
the agents as they are now; `failed` and `finished` are what happened in the
time asked for. Without `away_seconds` the last half hour is reported. The list
behind it is kept in memory only (`brain/src/away.ts`).

### `set_lead`

Makes an agent a lead, beside any others, and sends it the lead's brief. Sent
again for the same agent, it stops being a lead, and only its team ends. A worker
made a lead leaves its old team. `add_agent` with `"role": "lead"` makes the new
agent a lead.

```json
{ "type": "set_lead", "agent": "boss" }
```

### `package_answer`

The user's answer to one waiting package, found by its `id`. Approving merges its branches into the
main code and runs its commands; nothing else in the protocol can do either.

```json
{ "type": "package_answer", "id": "p3", "approve": true }
```

With `approve` false, an optional `note` (what should change) is passed to the lead in place of
"ask what they want changed". Nothing is merged either way.

## The review queue

Everything waiting for the user, as cards to go through one at a time (`brain/src/review.ts`).
A viewer asks with `{ "type": "review" }` and is answered, alone, with:

```json
{ "type": "review", "cards": [ { "id": "w:p3:api", "kind": "work", "agent": "api", "project": "shop",
  "title": "api's work", "summary": ["Added a login route.", "Passwords are compared as plain text."],
  "summaryBy": "model", "files": [{ "path": "src/login.ts", "added": 42, "removed": 3, "note": "new" }],
  "moreFiles": 0, "added": 42, "removed": 3, "tests": "passed", "testsLine": "Ran without an error: npm test",
  "risks": ["Changes what gets installed or run: package.json"], "detail": "diff ...",
  "packageId": "p3", "lead": "boss" } ] }
```

- `kind` is `request` (one agent asking one thing: answer with `approval`, using the card's
  `approvalId` and `allowId` / `denyId`), `work` (one worker's part of a waiting package: nothing to
  answer) or `package` (answer with `package_answer` and its `packageId`; it also has `commands`).
  Cards come in that order: requests, then each package's workers followed by the package.
- `summaryBy` says who wrote the two lines: `model` (a small conversation with no tools, from the
  changes themselves), `commits` (the commit messages, until or unless the model's arrive), `lead`
  (the first two lines of its notes) or `request`. A model's summary can be wrong; the counts,
  `tests` and `risks` are worked out by code and always sent beside it.
- `tests` is `passed`, `failed` or `none`, read from the agent's last test-like command.
- The queue only reads. Nothing is answered through it.

`{ "type": "review_changed" }` (brain to every viewer) says a summary has been written since: ask
again. A viewer should also ask again after a `state` or `package` message. `~/.nthplace/review.json`
may hold `{ "summaries": false }` to switch the model's summaries off, or `"model"` to change it.

## Fresh start

`{ "type": "fresh_start", "agent": "name" }` (viewer to brain) puts an agent's
conversation away and starts a new one, to save tokens. An agent that replied
within the time its conversation is kept (an hour) is first prompted for a
handoff note; one that has been idle longer is not asked, and the brain makes
the note from the record of its terminal. Then its session is replaced (its
terminal shows a system line) and the new session is prompted with the note,
after the lead's brief if it is a lead. Optional `"how": "ask"` or `"record"`
forces which. It is refused with an `error` while the agent or any of its
workers is busy.

## Who cleared a request

A `team` message with `event` `cleared` or `refused` carries `by`: `"lead"`, or
`"gatekeeper"` when the gatekeeper decided it without the lead being asked. The
worker's terminal gets a system line that begins "Allowed by the gatekeeper: "
or "Refused by the gatekeeper: " (as it does "Allowed by the lead: ").

## The cache timer

```json
{ "type": "cache", "agent": "api", "idleSeconds": 1080, "keptMinutes": 60, "context": 300000 }
```

Brain to viewer, for each agent: when its turn ends, on connect, and every five
minutes. `idleSeconds` is how long ago the agent last replied, measured by the
brain when the message is sent (-1 if it has not replied yet, and always -1 for a Gemini or Kiro agent, whose
stored-conversation time is not known); a viewer counts
on from the moment it receives the message, so its own clock need not be
right. `keptMinutes` is how long the service keeps the agent's conversation
stored after a reply (60 or 5). `context` is the conversation's size in tokens.
A prompt sent within `keptMinutes` of the last reply reads the stored
conversation, which is cheap; one sent later stores all `context` tokens again.

## Token usage

A viewer asks with `{ "type": "report", "kind": "usage" }` and is sent, alone,
`{ "type": "report", "kind": "usage", "title": "Tokens used", "text": "..." }`.
The text is plain lines: today's total, the total for the agents now running,
each team, then each agent (today, all time, replies, how full its context is,
its model), heaviest today first. The counts are read from each agent's own
conversation file on the PC (`brain/src/usage.ts`); nothing is estimated and
nothing is sent anywhere. They are tokens, not money.

When agents of more than one program run, the text also has a `BY PROGRAM
(side by side)` section, one line per program, and each non-Claude agent is
named with its program, e.g. `gem (Gemini): ...`. Gemini (Antigravity) agents
are counted in tokens like Claude Code's. Kiro reports no tokens: its agents
say `tokens not reported` and show Kiro's credits and how full its context is
(a percent) instead, and they are left out of the token totals (a line under
the totals names them), never counted as 0. The message shapes did not change.

## Rooms

Making a room (viewer to brain; never accepted from an agent's words):

- `{ "type": "make_room", "text": "an endless floor and ceiling" }` starts the
  agent `room-maker` with these words, or gives them to the one already there.
  The draft in the `rooms` message then has `"agent": "room-maker"`.
- `{ "type": "keep_room", "name": "Endless Hall", "replace": true }` copies the
  last good draft into the library. `name` left out keeps the recipe's own.
  Refused for a built-in room's name, and for a name already kept unless
  `replace`.
- `{ "type": "discard_room" }` removes the room maker, its copy and the draft.
- `{ "type": "remove_room", "id": "endless-hall" }` deletes a kept room.

A refusal comes back as an `error` message to the viewer that asked.

A room is the space around the user and the agents, built from a recipe: one
JSON file, data and never code. The format is `docs/rooms-plan.md` section 1;
`brain/src/rooms.ts` checks it. This version builds the top level, `grade`,
`sky`, `ground`, `haze`, `geometry`, `lights`, `particles` and `sound`; a recipe
with `agents` (tints and the calm zone, not built yet) is refused. Today's viewers ignore
message types they do not know, so these did not change the protocol version.

Which room is showing belongs to each device, like Void or Desk. It is not
shared.

### `rooms` (brain to viewer)

Sent on connect, and to every viewer when the library or the draft changes.

```json
{ "type": "rooms",
  "rooms": [ { "id": "nebula", "name": "Nebula", "description": "...", "source": "builtin", "ok": true, "problem": "", "cost": 16 } ],
  "draft": { "id": "draft", "agent": "", "revision": 4, "ok": false } }
```

`source` is `builtin` (the files in `brain/rooms`) or `kept` (`rooms/<id>.json`
in the brain's folder). A kept file that cannot be used is listed with
`ok: false` and its `problem`. `draft` is `null` when no room is being made.
The draft is the file `rooms-studio/room.json` in the brain's folder.

### `get_room` (viewer to brain) and `room` (brain to viewer)

```json
{ "type": "get_room", "id": "ember-sky" }
```

```json
{ "type": "room", "id": "ember-sky", "revision": 1, "cost": 17,
  "warnings": ["sky.clouds.brightness 5 is outside 0 to 0.3; using 0.3"],
  "recipe": { "format": 1, "id": "ember-sky", "...": "..." } }
```

`recipe` is normalised: every field present, defaults filled in, numbers inside
their ranges. `id` `draft` asks for the last good revision of the draft. The
answer goes only to the viewer that asked; when the room cannot be given it is
a `room_problem`.

### `watch_room` (viewer to brain)

```json
{ "type": "watch_room", "on": true }
```

A viewer that is watching is sent a `room` (with `id` `draft`) for each good
revision of the draft and a `room_problem` for each bad one, starting with the
latest of each. It stops with `on: false` or on disconnect.

The brain reads the draft 500 ms after its last change: only a regular file,
never a link, at most 64 KB. A file that is not JSON gets 2 more seconds first,
since it may be half written.

### `room_problem` (brain to viewer)

```json
{ "type": "room_problem", "id": "draft", "revision": 5,
  "errors": ["sky.clouds.brightness must be a number"] }
```

Each error names its field. A bad recipe is refused whole; the room on show
stays.

### `room_status` (viewer to brain, then brain to the other viewers)

What a headset found when it built a room.

```json
{ "type": "room_status", "id": "draft", "revision": 4, "ok": true,
  "level": 0, "fps": 71.8, "worstMs": 19, "problem": "" }
```

`level` is 0 for the full room. The brain keeps the last one and sends it to a
viewer that connects later.

## Approval rules

- Requests are settled in three tiers. Tier 1: for an agent in its own copy of a
  repository, the brain allows changes inside that copy (not to git's own
  files, Claude Code's settings or `node_modules`) and read-only commands from a short list, alone or chained, by rule
  (`brain/src/rules.ts`). Tier 2: a lead may allow or refuse other requests
  that stay inside the copy of one of its own workers. Tier 3: everything else waits for the user,
  as does every request from an agent that is not a worker.
- A request for the user stays pending until a viewer answers it, the user stops
  the turn, or the agent withdraws it.
- Every agent is held in its "always ask" mode. If an agent leaves that mode,
  the brain puts it back, and stops the agent if it cannot.
- Allow rules in the user's own Claude Code settings cannot skip the UI for
  shell commands, file edits, or web access: the brain adds 'ask' rules that
  outrank them.
- Known gap: MCP tools the user has explicitly allowed in their Claude Code
  settings still run without a request.
