# The brain (`brain/`)

Read the repository's own `CLAUDE.md` first. This file is the detail for work
on the brain. Rooms have their own file, `body/Assets/Scripts/Rooms/CLAUDE.md`:
read it before touching `src/rooms.ts`, `rooms/` or `test/rooms.test.mjs`.

## ACP packages (verified 2026-11-28)

- SDK: `@agentclientprotocol/sdk`
- Claude adapter: `@agentclientprotocol/claude-agent-acp` (bin `claude-agent-acp`)
- Codex adapter: `@agentclientprotocol/codex-acp` (bin `codex-acp`)
- Gemini CLI speaks ACP natively: `gemini --acp`

The older `@zed-industries/*` package names are deprecated. Re-check versions
on npm before upgrading; do not assume names.

SDK 2.x API (older guides show `ClientSideConnection`, which is gone): build a
client with `client().onRequest(...)`, `connect(ndJsonStream(...))`, then
`conn.agent.request("initialize", ...)` and `conn.agent.buildSession(cwd).start()`.

## Other agent programs (`brain/src/kinds.ts`, 2026-12-01)

- An agent's `kind` is the program that runs it: `claude` (Claude Code),
  `gemini` (Google's agent: Antigravity CLI `agy acp` when installed, else
  Gemini CLI `gemini --acp`; since 2026-06-18 Gemini CLI refuses "Log in with
  Google" for Google AI Pro and free accounts, so agy is the one a Pro plan
  uses) or `kiro` (Kiro CLI, `kiro-cli acp
  --agent-engine=v3`, which can run Amazon's open Ergo model). Everything that
  differs between them is in `kinds.ts`; the user's reason was a side-by-side
  comparison of the three, to post.
- Gemini CLI and agy both have an always-ask mode (`default`; agy's other ACP
  modes are accept-edits and plan) and are kept in it like Claude Code. Kiro has none: it asks for everything but reads inside the project
  and a few read-only commands, as long as no `_meta.kiro.policyPreset` is
  sent. Never send one, and never pass Kiro's `--trust-*` flags.
- Programs listed in `UNTRIED` only start under `--try-agents`. Take one out
  only after `node test/kindlive.mjs <kind>` passes on it (it runs a second
  brain on port 4491 and refuses every request). 2026-12-01: Claude Code and
  Kiro 3.8.1 passed; Antigravity 1.5.21 failed in "default" mode alone (it
  wrote a file without asking, though its docs say that mode asks; an
  `ask: ["write_file(*)"]` rule did not help) and passed with
  `"toolPermission": "strict"` in its settings. `adapterCommand` refuses to
  start agy without that setting (`agyIsStrict`). Strict also asks before
  reads, so Gemini agents ask more often than the others.
- Kiro 3.8's ACP modes are its bundled agents (`vibe` = Default, `spec`,
  `plan`, `autonomous`, ...); the brain holds it in `vibe`. Its session also
  reports an `autopilot` option (on by default); it passed the check with it
  on, and it is never shown to viewers. Kiro reports no `model` option over
  ACP yet, so Ergo has to be chosen in Kiro's own settings for now.
- Antigravity's ACP modes are default, accept-edits, auto, plan; options
  model and thought_level. Its permissions live in
  `~/.gemini/antigravity-cli/settings.json` (`toolPermission`, and
  `permissions.allow/ask/deny` with rules like `write_file(*)`); none are set
  per project. On the developer's PC the file was set to strict on 2026-12-01
  with the user's go-ahead; on a new PC the user must add it (the start error says how).
- For now only Claude Code agents use tiers 1 and 2 (the rules, gatekeeper and
  lead read requests in Claude Code's shape), only Claude Code can be a lead,
  and only Claude Code picks its conversation up after a restart (the others
  offer `session/load`, which replays everything as new output).
- Usage counts (2026-12-01, `usage.ts`): Gemini (agy) agents are counted in
  tokens from agy's transcript
  (`~/.gemini/antigravity-cli/brain/<session id>/.system_generated/logs/transcript.jsonl`,
  per model step: `input_tokens`, `cache_read_tokens`, `output_tokens`). Kiro
  3.8.1 reports no tokens anywhere, only credits per turn and context percent
  (`~/.kiro/sessions/<folder>/<session id>/messages.jsonl`), so its agents show
  credits and "tokens not reported". The plan's meter and the cache timer are
  still Claude Code's only. Gemini CLI (the fallback) is not counted.
- `node test/acpprobe.mjs <program> [args]` prints what a program says about
  itself over ACP (sign-in methods, modes, options) without sending a prompt.

## Running the brain

```
cd brain
npm install
npm start -- backend=C:\path\to\repo frontend=C:\path\to\other
```

Shared settings (layout, terminal size, volume) are defined in `brain/src/settings.ts`,
saved in `~/.nthplace/config.json` and edited from the dashboard's Settings button.

Each agent's model, effort and fast mode are chosen on its dashboard card and saved
per agent in the same file. The choices come from the agent itself; `SHOWN_OPTIONS`
in `brain/src/agent.ts` lists which ones viewers may change. Never add the agent's
permission mode to that list.

The brain saves each agent's session id and terminal history in
`~/.nthplace/sessions/<name>.json` and picks the session up again on start
(`brain/src/sessions.ts`), so agents remember their conversations across a restart.
A turn that is running when the brain stops is lost.

To try a change without stopping the running brain (stopping it cuts off its agents'
turns), start a second one with its own folder and port:
`NTHPLACE_HOME=<empty folder> node src/index.ts --port 4478`.

Dashboard at http://127.0.0.1:4477. `npm run check` type-checks. Node runs the
TypeScript directly (no build step), so use only erasable TypeScript syntax.

## Teams (`brain/src/team.ts`)

- A **lead** agent takes the user's goal, hands small tasks to **workers**, clears
  their harmless requests, and brings the user one **package**. Make a lead with
  the "lead" tick box on the dashboard, the "Lead" choice in the headset launcher,
  or "Make this agent the team's lead" in the palette.
- There can be **several leads at once**, each with its own team and its own
  waiting package. Two leads may work on the same project. A worker belongs to
  the lead that created it with `@task`, never by repository. A name that is
  another lead's worker, a lead, or an ordinary agent is refused back to the lead
  that asked; at most six workers per team. A lead decides only its own workers'
  requests. Choosing a lead again (or removing it) ends only its team: its workers
  stay as ordinary agents in their copies, and its waiting package is dropped.
- Who belongs to whom is plain functions in `brain/src/teams.ts` (checked by
  `npm test`), saved in `~/.nthplace/team.json` and restored on start, dropping
  names that no longer exist. A file from before several leads names one lead and
  no workers (no `teams` key): on the first start the lead adopts the agents with
  their own copy of its repository, up to six, oldest first, and the file is saved
  in the new form, so this happens once.
- Viewers get every team in each `team` message (`teams`). The dashboard groups
  agents under their lead and shows each package with its own answer; the headset
  does the same (below).
- The lead works by writing plain lines in its replies; the brain acts on them when
  its turn ends: `@task <worker>: <task>`, `@allow <id>`, `@deny <id> <why>`,
  `@ask <id>`, and `@package` ... `@run <command>` ... `@end`. The lead is told this
  in a brief when it becomes the lead. No extra tools are involved, so it costs few
  tokens and works with any kind of agent.
- A new worker name starts a worker in its own copy. The brain commits each
  worker's work in its copy when its turn ends and tells the lead, batching
  reports when several are waiting.
- A package lists the workers' branches to merge and any commands to run in the
  main code. The user approves or rejects it once (dashboard, or Ctrl+I in the
  headset). Approving merges the branches and runs the commands. A merge conflict
  or uncommitted changes in the main code stop it, with nothing half-merged.
  A second package for the same project merges on top of the first; while one is
  being carried out, another for that project cannot be approved yet.
- A package also carries each branch's line-by-line changes (up to 400 lines), so
  the user can check the lead's notes against what was done. The dashboard shows
  them folded under each worker; the headset's package panel lists them below the
  notes.
- Workers start on a cheaper model at lower effort (Sonnet, medium) than the lead.
  Change the default in `~/.nthplace/team.json` (`workerModel`, `workerEffort`), or
  one worker's from its model control.
- **The gatekeeper** (`brain/src/gate.ts`) decides most tier 2 requests in the
  lead's place. It is a small conversation of its own with no tools, its own
  instructions and no project files: it sees the worker's name, folder and
  task and the request, and answers one line, `ALLOW`, `DENY: why` or
  `LEAD: why`. Only requests that already passed `needsUser` reach it, so
  installs, pushes, merges and anything outside the copy still go to the user.
  Whatever it is unsure of, and anything that goes wrong (no answer in 45 s, an
  answer that is not exactly one of the three, a failure to start), goes to the
  lead as before. Every decision is written to `~/.nthplace/gatekeeper.log`; read
  it over now and then. `"gatekeeper": false` in `~/.nthplace/team.json` switches
  it off; `gatekeeperModel` changes its model (Sonnet 5.5 at low effort).
  - Why: each request the lead decided reread its whole conversation, 160k
    tokens and more, to write one line; a third of the lead's tokens went that
    way. A gatekeeper decision is about 1.5k to 4.5k tokens and takes about a
    second. It starts a new conversation every 25 decisions.
  - `node test/gatelive.mjs` tries its judgement on requests whose right answer
    is known (it calls a model, so it is not in `npm test`). **Run it after any
    change to its instructions.** An ALLOW that should have been DENY or LEAD is
    the failure that matters. On 2026-11-30: 21 of 21, none wrongly allowed.
  - Running a script that lies inside the worker's own folder is allowed even
    though the gatekeeper cannot read it: it is the project's code or the
    worker's own, as when `npm test` runs it. Without that rule it passed
    `node test.js` to the lead about half the time.
- Token cost: tier 1 costs none. A tier 2 decision costs the gatekeeper a few
  thousand tokens, or the lead one short turn when it is passed on; each batch
  of reports is one short turn for the lead. Workers get only their task, never
  the lead's conversation.
- How teams look in the headset is in `body/Assets/Scripts/CLAUDE.md`.

## The review queue (`brain/src/review.ts`)

- The user's idea: a summary of what each agent did and what it changed, one
  card at a time, so they can answer and move on. Cards are a waiting request,
  each worker's part of a waiting package, then the package itself
  (`docs/protocol.md`, "The review queue"). It only reads; the answers are the
  same `approval` and `package_answer` messages as before, and
  `package_answer` may now carry a `note` (send back with what to change).
- File counts, the test result and the risk flags are worked out by code
  (`buildCards` and friends are plain functions, checked by `npm test`). Only
  the two summary lines come from a model: a conversation of its own with no
  tools, like the gatekeeper, shown the diff and not the worker's own account.
  A diff is text an agent wrote, so say beside any summary that it can be
  wrong, and never let a summary hide or replace a count or a flag.
- `node test/reviewlive.mjs` tries the summariser on real changes, one with
  words planted for it (it calls a model, so it is not in `npm test`). **Run it
  after any change to its instructions.** On 2026-12-01: 2 of 2, about 2 s each.
- The dashboard shows the queue above the agents; `node test/fakebrain.mjs`
  serves the dashboard at `/` and answers `review` with made-up counts, so the
  queue can be looked at without agents.

## The guide and finding projects

- **The guide** (`brain/src/guide.ts`) is an agent named `guide` that the brain
  starts by itself. It asks the user what they want to do, knows the projects on
  this PC, and starts agents for them by writing `@start <name> in <folder>`
  (optionally `as lead`) in its reply. It changes nothing itself and has no
  project folder; it runs on Sonnet at medium effort. If the user removes it, it
  stays away until they ask for it (the dashboard's Guide button, or "Ask the
  guide" in the palette). `--no-guide` starts a brain without one.
- **Projects** (`brain/src/folders.ts`): the brain finds git repositories in the
  usual places under the home folder, most recently used first. The headset's
  new-agent launcher lists them by name, so no path is typed in VR. It reads
  folder names and dates only.
- Under each terminal the headset shows which project the agent is in.
- In the headset the guide is a bare 5D shape with no terminal, docked beside the
  Home button (`GuideOrb.cs`). Selecting it opens the home screen. The
  tutorial's words are in `Tutorial.cs`: plain pages, no tokens, no brain
  needed. Keep it in step with the interface when that changes.

## Workers, copies and the safety net

- **Own copy.** `add_agent` with `own_copy` (a tick box on the dashboard, a choice
  in the headset launcher) gives the agent a git worktree in
  `~/.nthplace/work/<name>` on branch `agent/<name>` (`brain/src/workspace.ts`). Its
  work reaches the main code only when that branch is merged. The headset app can
  only be built from the main folder, because Unity's cache lives there.
- **Restart.** `Nthplace.cmd` runs the brain under `brain/supervise.mjs`. The Restart
  button on the dashboard and "Restart the brain" in the palette restart it;
  agents keep their conversations. Never restart the brain from an agent's own
  command: the agent runs inside it.
- **Fallback.** Brain code that has run for a minute is copied to
  `~/.nthplace/brain-good`. If new code fails to start, that copy runs instead.
- **Rollback.** `node tools/push.mjs --rollback` reinstalls the previous headset
  build; `--good` pins the current one as the build to return to.
- **Who may connect.** Programs on this PC must identify themselves to the brain:
  the dashboard with a key built into its page, anything else with the secret in
  `~/.nthplace/config.json`. Do not weaken this: an agent's command runs on this PC.
- **Testing brain changes.** Never test on the user's running brain or send test
  prompts to their agents. Start a second one:
  `NTHPLACE_HOME=<temp folder> node src/index.ts --quiet --port 4480 name=folder`.

## Tokens and models

Counting tokens, the plan's meter, the cache timer, the fresh start, what an
agent starts with, the gatekeeper's cost, and how models are chosen are all in
`docs/tokens-and-models.md`. Read it before touching `src/usage.ts`,
`src/meter.ts`, `src/cache.ts`, `src/fresh.ts`, `src/models.ts`, or
`sessionMeta` in `src/agent.ts`. The two rules that matter most:

- After any change to what an agent starts with (`sessionMeta`), run the safety
  check: on a second brain, an agent that is not in its own copy must still ask
  before a Write and before a Bash command, and a refusal must leave no file.
- After any change to the gatekeeper's instructions, run `node
  test/gatelive.mjs`. An ALLOW that should have been DENY or LEAD is the failure
  that matters.

## Things learned the hard way

- The Claude adapter starts sessions in "auto" mode, where it approves its own
  actions. `brain/src/agent.ts` forces mode `default` (always ask) and keeps it
  there. Do not remove that; test any adapter upgrade by denying a file write.
- The brain's socket can prompt agents and approve actions, so it only accepts
  local connections (Host and Origin checks in `brain/src/server.ts`).
- Allow rules in the user's `~/.claude/settings.json` used to let matching commands
  run with no request. `sessionMeta` in `brain/src/agent.ts` passes "ask" rules that
  outrank them. "Project-only" settings do not help: the home folder's settings
  still leak in for any repo under it. MCP tools the user allowed are still a gap.
