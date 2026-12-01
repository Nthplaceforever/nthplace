# Approvals plan: packages for every agent

The user's decision: "we do not need to approve every little command and step,
just overarching ideas and summaries, so that we can focus on higher level
decisions. We need packages, just like the lead sends."

This is a plan. Nothing here is built.

## 0. Read this first

### The hard line stays

These always reach the user: deleting, installing, pushing, merging into main,
a headset build, restarting the brain, anything outside the copy, and Nthplace's
own settings. This plan changes **how** they reach the user (in a package, not
one pop-up each). It never lets anyone else say yes to them.

### A copy is not a sandbox

An agent's copy is a folder and a git branch. Nothing stops a program from
leaving it.

When an agent runs its tests, its own code runs on this PC **with your rights**.
It can:

- read, change or delete any file you can, in any folder;
- use the network, so also send files away;
- read `~/.nthplace/config.json`, take the brain's secret, connect as a viewer,
  and **approve its own package**;
- read saved logins on this PC, and push with them;
- change the shared `node_modules` and the shared `.git` folder, which the main
  code uses too;
- start programs that keep running after the task.

The rules read the **text of a command**. They cannot see what the command does
once it runs. So the hard line is firm only while no agent code runs. After
that it rests on the agent behaving. This is already true today whenever a lead
or the user allows `npm test`.

Real confinement needs a separate Windows account, a virtual machine or a
container without your files. That is a later project. This plan does not
provide it.

### Holes in today's code (fix first)

Found by reading the code. The rows marked "checked" were also confirmed by
calling the functions in `rules.ts`. None was tried with a live agent.

| Hole | Why it matters | Status |
|---|---|---|
| Tier 1 allows editing `.git` in the copy | it is the pointer to the repository; redirected, a later read-only `git status` or the brain's own commit could run a chosen program | edit allowed: checked. The rest: not tried |
| Tier 1 allows editing `.claude/` and `.mcp.json` | project settings can hold hooks or tool servers that run without a request | edit allowed: checked. Whether the adapter loads them: not tried |
| Tier 1 allows editing under `node_modules` | it is a link into the **main** project, so the edit lands outside the copy | edit allowed: checked. The link: `workspace.ts` |
| A lead may clear `git update-ref refs/heads/main HEAD` and `git branch -f main HEAD` | that moves main with no package | checked |
| A lead may clear `git config core.hooksPath ...` | changes the shared repository's settings | checked |
| A lead may clear `npm i x` | installing; only the word `install` is matched | checked |
| A package merges a **branch name** | commits made after you read the diff are merged too | `team.ts` |
| The diff stops at 400 lines, files at 40, commits at 12 | you can approve what you never saw | `team.ts` |
| Any agent in a copy of the lead's repository counts as its worker | a solo agent would be run by the lead and swept into its package | `workers()` in `team.ts` |
| One waiting package, held in memory | a second replaces the first; a restart loses it | `team.ts` |
| A second branch that conflicts leaves the first merged | "nothing half-merged" holds per branch only | `answerPackage` |

These are phase 0. Do not add quieter approvals before them.

## 1. An agent on its own

### Its own copy by default

- New agents get `own_copy` unless the user turns it off.
- Clients send the field today, so each must change: the dashboard tick box
  starts ticked, the headset's Home and launcher send `true`, and the guide's
  `@start` makes a copy.
- Agents named on the command line, and agents already saved, stay as they are.
- The guide itself gets no copy. A lead gets none.
- The "Reviewer" role stays in the main folder: it reads uncommitted changes.
- Not a git repository, or no commit yet: start in the main folder and say so.
- The main folder has uncommitted changes: the copy does not contain them. Say
  so when starting.
- A copy is made of the whole repository. If the user picked a subfolder, start
  the agent in the same subfolder of the copy.
- The Unity app can only be built from the main folder. Say so in the brief.

### Its brief

Sent once, with the first prompt:

> You are in your own copy of the repository. Change files freely here. Do not
> ask the user about small steps. If a request is refused, carry on without it;
> it is listed for the user in your package. When the work is done, write a
> package:
>
> @package
> <line 1: what changed>
> <line 2: what the user should know before approving>
>
> <details: what you checked, what you did not, what you are unsure about>
> @run <a command to run in the main code after merging, only if truly needed>
> @end
>
> If you need a decision only the user can make, write
> `@question <one question>` and stop.

### When a package is made

1. At the end of every turn the **brain** commits the copy's changes, with git
   hooks switched off. The agent never needs to commit.
2. The agent wrote `@package`: make the package.
3. It wrote `@question`: put the question in the inbox. No package yet.
4. It wrote neither, and its branch has work main lacks: ask once, "Finished?
   Write @package, or @question." This costs one short turn.
5. Still neither: make a package anyway, using the agent's last words, marked
   **"the agent wrote no summary"**. Work is never lost silently.
6. No changes and no commands: no package. The answer is just a finished turn.

A turn that fails or is stopped makes no package. Its work stays committed in
the copy, and the inbox shows the failure.

### One package per agent

- A package is the whole difference between the branch and main.
- A newer package from the same agent replaces the waiting one. Answering the
  old one fails with "that package is no longer waiting".
- It records the **commit id**. Approving merges that commit, nothing later.
- It records main's commit too. If main moved, say so; merge if clean.
- It shows true totals: files, lines added and removed, and what is hidden.
  Hidden parts can be opened. Binary files are listed.
- Changes to sensitive paths are flagged at the top: `.claude/`, `.mcp.json`,
  `package.json` scripts, lock files, git attributes, CI files, `brain/src`,
  `tools/`.
- Commands are shown in full. They run in the main code after the merge.
- **Reject** may carry a note, which goes back to the agent as a prompt.
- After a merge the brain brings the copy up to main, if it is clean.

### How it differs from the lead's package

| | Solo agent | Lead |
|---|---|---|
| Who writes it | the agent that did the work | the lead, about its workers |
| Branches | one | one per worker |
| Second pair of eyes | none: the summary is self-reported | a lead read short reports |
| When | rules above | `@package` only, as today |

Both use one format and one list. The first two lines are the summary.

## 2. Requests that are not tier 1, with no lead

### The three choices

| | (a) Task grant | (b) Batch into the package | (c) Reviewer agent |
|---|---|---|---|
| Can the agent test its work? | yes, granted commands | **no** | yes, what the reviewer allows |
| Interruptions | none | none | few |
| Extra tokens | none | none | a turn per decision |
| Runs code before you decide | yes | no | yes |
| Main risk | the granted command runs whatever the agent wrote | untested packages | false comfort |

**(a)** A grant for `npm test` is a grant for any code, because the agent can
edit the test files without asking. It is honest only if offered as: "this agent
may run code on this PC for this task".

**(b)** Safest. But an agent that cannot test hands you guesses, and the first
run happens in your main code after the merge, or needs another round trip.

**(c)** The reviewer sees the command text, not what it does. `npm test` looks
harmless every time. It can also be talked into things by text the agent
controls. My guess at cost: a Claude Code turn carries roughly 15,000 to 30,000
input tokens, mostly cached, plus a few hundred out, and it grows with the
reviewer's history. Thirty requests could be about a million mostly-cached input
tokens. **Not measured.**

### Recommendation: (a), narrow, with (b) for everything else

- **Off by default.** Without a grant, the agent works as in (b).
- Given when starting the agent, or later from its card. One tick:
  **"May run these in its copy for this task"**, followed by the exact commands.
- The brain suggests commands from the project (`npm test`, `npm run check`,
  `npm run build`). The user ticks or types them. No categories, no wildcards.
- A request matches only if it **is** a granted command. Allowed around it, and
  nothing else: `cd <its copy> &&` in front, and `2>&1`, `| tail -N` or
  `| head -N` behind.
- A grant never covers anything `needsUser` marks. That check runs first.
- It ends when the package is made, the agent is removed, or the user turns it
  off. A reply to "send back" starts without it unless ticked again.
- If the `scripts` in `package.json` change, the grant pauses. This is a
  tripwire, not protection: test files can change freely.
- Each use is counted, and the package says "ran `npm test` 6 times".
- The grant lives in the brain's settings. No file in the copy can add one.
- It is the user's own approval given early. It adds nothing to tier 1.

What to tell the user on the tick box:

> This lets the agent run code on this PC with your rights, without asking
> again. Its copy does not contain that code. Tick it only for projects and
> tasks you would let it do unwatched.

Token cost: none beyond the agent's own work. Risk: as in section 0. A reviewer
agent would not reduce that risk enough to pay for it.

### What happens to everything else

For an agent in its own copy that sends packages, a request that is not tier 1,
not granted and has no lead:

1. The brain **refuses** it at once. Nothing runs.
2. The brain records it itself. It does not rely on the agent to report it.
3. The agent carries on.
4. The package has a section **"Asked for and not done"**.

Each such item can be answered from the package:

- **After merging:** run it in the main code, like `@run`. Only if the user
  ticks it. Nothing is ticked at first.
- **Let it, and continue:** the brain prompts the agent to try again, and allows
  that exact command **once**.

So everything on the hard line still reaches the user, bundled. Nobody else can
allow it.

An agent that is truly stuck writes `@question`. A per-agent switch, "ask me at
once", keeps today's pop-ups.

Workers with a lead keep tier 2. Their tier 3 requests can use the same list
later (phase 6), added to the lead's package.

## 3. What the user sees

### One inbox

One list, newest need first, the same in headset and dashboard. Three kinds:

| Kind | First two lines | Buttons |
|---|---|---|
| Package | the agent's summary | Approve, Reject, Send back, Open |
| Question | the question, and who asks | Answer |
| Failure | what failed, the task | Open, Dismiss |

Requests from agents **not** in a copy also appear here, as today.

Opening a package shows, in order: summary, warnings (sensitive paths, main
moved, no summary, grant used), asked-for-and-not-done, commands, files, diff.

### Nothing else interrupts

| Event, for a packaging agent | Today | New |
|---|---|---|
| A small request | amber, voice, pop-up | silent; listed in the package |
| Turn finished | voice, sound | silent |
| Package ready | voice, flash | voice, one card |
| Question | none | voice, one card |
| Failure | voice | one card, no voice |

The shape still turns and the terminal still scrolls. Looking is always
possible. Nothing requires it.

### "While you were out" (`away.ts`, `Away.cs`)

- "Needs you" lists every waiting package and question, one row each, with the
  first summary line. Today it takes one package.
- A packaging agent's finished turns are folded into one "working" or "ready"
  row, so small turns do not fill the screen.
- Merged packages stay under "finished".
- The headset screen already draws rows from text, so it needs no change for
  this unless a new row type is added.

### Notice cards

`Notices.cs` is on the branch `agent/notices`, **not yet in main**. It shows a
card when an agent finishes, fails or needs an answer. After it merges:

- no "finished" card for a packaging agent;
- a card for a package or question, whose "Go" opens it in the inbox.

## 4. Agents not in a copy

**Nothing changes.** Every request is asked, one at a time, as `CLAUDE.md` says.
No package, no grant, no quiet refusal. Their changes are already in the main
code, so there is nothing to merge or hold back.

- This covers agents started from the command line, saved agents, and any agent
  the user starts with the copy switched off.
- Their requests show in the same inbox.
- A card says "works in your main code: asks about everything".
- To move one to packages, start a new agent. Its conversation does not move.
- `--ask-everything` still asks about everything, copy or not, and ignores
  grants.

## 5. Phases

Each is small enough for one worker. Stop after each for "go". Brain code runs
from the main folder, so a brain change needs a merge **and the user restarting
the brain**. A restart cuts off running turns.

Tests go in `brain/test/rules.test.mjs`. To be testable there, put matching and
parsing in `rules.ts` as plain functions.

| Phase | What | Restart? |
|---|---|---|
| 0a | Close the rule holes | **yes** |
| 0b | Make packages honest | **yes** |
| 1 | Many packages, saved | **yes** |
| 2 | Solo agents send packages | **yes** |
| 3 | Quiet refusals | **yes** |
| 4 | Dashboard inbox | no: the page is read on each load (reload it) |
| 5 | Headset inbox | no: needs a headset build |
| 6 | Task grants | **yes** |
| 7 | Quiet: voice, away, cards | **yes**, plus a headset build |

Until 4 and 5 ship, phases 2 and 3 must stay switched off per agent, or the
user cannot see the lists. Add the switch in phase 2, default off, and turn it
on by default in phase 5.

### 0a. Rule holes

- `brain/src/rules.ts`: no tier 1 for any path with a `.git`, `.claude` or
  `.mcp.json` part; resolve links before "inside" (nearest existing parent).
  `needsUser` true for `git` subcommands that move other branches or change
  settings (`update-ref`, `branch -f/-D/-M`, `checkout`/`switch` of main,
  `config`, `worktree`, `remote`, `symbolic-ref`, options before the
  subcommand), for `npm i`, `add`, `ci`, `uninstall` forms and the same for
  other package managers, and for paths through links.
- `brain/src/team.ts`: brain's git calls run with hooks and `fsmonitor` off.
- Tests: one case for every row in section 0's table that `rules.ts` covers,
  plus look-alikes that must still pass (`git status`, `git commit -m x`).
- Messages: none.
- This is a block list. It will never be complete. Say so in a comment.

### 0b. Honest packages

- `brain/src/team.ts`: store and merge commit ids; check all merges first (a
  trial merge) so a conflict leaves main untouched; explicit worker list saved
  in `team.json`, replacing "same repository".
- `brain/src/workspace.ts`: totals, sensitive paths.
- `brain/src/protocol.ts`, `docs/protocol.md`: `package.merges[]` gains
  `commit`, `added`, `removed`, `hiddenLines`; package gains `warnings: []`.
- Tests: `warningsFor(paths)`.

### 1. Many packages

- New `brain/src/packages.ts`: moved from `team.ts`; one waiting package per
  sender; saved in `~/.nthplace/packages.json`; reload checks commits still exist.
- `team.ts`, `server.ts`, `away.ts` (list, not one), `speech.ts`.
- `protocol.ts`, `docs/protocol.md`: `package` gains `kind` (`team`, `solo`),
  `agent`, `summary` (two lines), `created`. `lead` stays, set to the sender, so
  old viewers still work. New `{"type":"package_gone","id"}`. A new viewer keeps
  a map by `id`. `report` kind `changes` unchanged.
- Tests: `parsePackage(text)` in `rules.ts`; `away.test.mjs` for two packages.

### 2. Solo packages

- New `brain/src/solo.ts`: brief, turn-end commit, `@package`, `@question`, one
  reminder, fallback package.
- `server.ts` (`add_agent`: `own_copy` default, `packages`), `store.ts` and
  `index.ts` (save each agent's `packages` and `ask_now`; `saveAgents` keeps
  only name, folder and options today), `guide.ts`, `workspace.ts` (subfolder,
  warnings, bring up to date).
- Protocol: `add_agent` gains `packages`; snapshot agent gains `packages`; new
  `{"type":"question","id","agent","text"}` and viewer
  `{"type":"question_answer","id","text"}`; `package_answer` gains `note`.
- Tests: parsing; "made or not" decision as a pure function over (wrote
  package, wrote question, has work, already reminded).

### 3. Quiet refusals

- `agent.ts` (`#onPermission`: after tier 1, team members go to the lead;
  packaging solo agents are refused and recorded; others ask as now),
  `solo.ts`, `packages.ts`.
- Protocol: package gains `wanted: [{id, title, command, kind}]`;
  `package_answer` gains `run: [ids]`; viewer
  `{"type":"allow_once","package","wanted"}`; agent setting
  `{"type":"set_ask_now","agent","on"}`.
- Only commands can be ticked to run. Other kinds are shown only.
- Tests: `route(agentFacts, request)` returns `rule`, `lead`, `record` or `ask`.
  Check that a main-folder agent always gets `ask`, and `--ask-everything` too.
- `CLAUDE.md`: reword the tiers (needs the user's yes, question 4).

### 4. Dashboard inbox

- `brain/public/index.html` only: one inbox at the top, two-line summaries,
  details on open, tick boxes, the copy box ticked.
- Messages: uses those above.

### 5. Headset inbox

- New `body/Assets/Scripts/Inbox.cs` (keeps packages and questions).
- `Menus.cs` (today holds one package), `Dock.cs` (count), `Home.cs` (send
  `own_copy` and `packages`), `BrainClient.cs` (new types), `Tutorial.cs`.
- Do after `agent/notices` merges, to avoid two sets of edits to `Menus.cs`.

### 6. Task grants

- `rules.ts`: `grantAllows(copy, grant, command)`.
- `agent.ts`, `solo.ts`, `store.ts` (grant), `workspace.ts` (suggested
  commands, scripts fingerprint), `index.html`, `Home.cs`, `AgentBar.cs`.
- Protocol: `add_agent` gains `grant: [commands]`; viewer
  `{"type":"set_grant","agent","commands":[]}`; snapshot gains `grant`; report
  kind `commands` for a folder.
- Optional here: workers' tier 3 requests join the lead's package.
- Tests: exact match; each allowed wrapper; refused: a second command, `;`, an
  added argument, another folder, a granted command containing a hard-line word,
  a paused grant.

### 7. Quiet

- `speech.ts` (no "done" for packaging agents), `away.ts`, `Notices.cs`.
- Tests: `away.test.mjs`.

## 6. Questions for the user

1. Do you accept that a task grant lets that agent run code with your rights,
   including code that could approve its own package? If not, we build only
   "batch into the package", and agents cannot test until you allow it.
2. When an agent wants something on the hard line mid-task, may Nthplace refuse it
   quietly and list it in the package (planned), or should it ask you at once?
3. Should a new agent get its own copy even when your project has uncommitted
   changes that the copy will not contain? The plan says yes, with a warning.
4. May `CLAUDE.md` be reworded so tier 3 items may arrive refused-and-listed,
   and so a task grant from you counts as your approval?
