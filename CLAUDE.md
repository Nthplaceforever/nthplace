# Nthplace

The product is called Nthplace (nthplace.com), in what people read and in the
code: `namespace Nthplace`, `com.nthplace.app`, `NTHPLACE_HOME`,
`X-Nthplace-Token`, `~/.nthplace`.

**On a PC set up before the rename the settings folder is still `~/.orrery`**
(the project's first name was Orrery). The brain uses `~/.nthplace` only where
no `~/.orrery` exists, and never moves the old one: agents' conversations and
their copies of the code are tied to the paths inside it. So wherever these
notes say `~/.nthplace`, read "the settings folder", and on this PC look in
`~/.orrery`. `ORRERY_HOME` and the `X-Orrery-Token` header are still accepted.
The working folder itself may still be named `orrery`. "Nebula" (the second
name) is now only the name of a room and of the cloud in the sky.

Mission control for AI coding agents in VR.

## Product

The user sits at their PC with a Meta Quest 3 wired over USB-C (Quest Link).
Each agent (Claude Code, Codex, Gemini CLI) appears as a grey 4D shape with its
own terminal around the desk. The user looks at or pinches to select an agent,
and types on the keyboard to act.

Two modes:

- **Void**: a custom dark space.
- **Desk**: passthrough, agents float around the real desk.

## Architecture (fixed)

- **Brain** (`/brain`): a local PC service (TypeScript, Node) that runs agents
  via the Agent Client Protocol (ACP) and broadcasts their state over a local
  WebSocket.
- **Body** (`/body`): a Unity (OpenXR) app that reads that state and renders the
  shapes. One project, two targets: a native Quest app (the product: no Link,
  Bluetooth keyboard, real passthrough) and PC VR over Quest Link (the fast way
  to try changes from the editor).
- `/docs/protocol.md` is the contract between the two. Change the brain and
  the doc together.

## Rules

- **The brain is useful without the headset.** Everything must work from the
  2D web dashboard alone; the headset is a second view, never a requirement.
- **Approvals come in three tiers** (the user's decision, replacing "never
  auto-approve"):
  1. *Rules.* An agent working in its own copy of a repository may change files
     in that copy and run a short list of read-only commands, with nobody asked
     (`brain/src/rules.ts`, checked by `npm test`). Commands may be joined with
     `&&`, `;` or `|` when every part is read-only under both bash and
     PowerShell; git's own files, `.claude`, `.mcp.json`, `node_modules`, edits
     through a link out of the copy, and anything that changes the copy through
     git (such as `git merge`) are not tier 1. Never add anything here that can run
     code, use the network, or reach outside the copy.
  2. *Gatekeeper, then lead.* Other requests that stay inside a worker's copy,
     such as running a test there, are decided by the gatekeeper, a small
     separate conversation (`brain/src/gate.ts`); what it is unsure of goes to
     the worker's lead.
  3. *The user, always.* Anything outside a worker's copy, deleting, installing,
     pushing, merging into the main code, pushing a build to the headset,
     restarting the brain, Nthplace's own settings. These reach the user as one
     package to review with patch notes, not one request at a time.
     `needsUser` in `rules.ts` decides what a lead may never clear, including
     installs by any package manager, git commands that move other branches or
     change settings (and any option before git's subcommand), and git's or
     Claude Code's own files. For commands that is a block list: it can never be
     complete.
  An agent that is not in its own copy is asked about everything, as before.
- Agents use the user's own subscriptions and auth. We never resell tokens.
- Keep it simple. No frameworks unless there is a clear reason.
- Ask before installing anything global.
- Small commits with clear messages.
- Work in gated phases: stop after each phase and wait for "go".

## Rules that hold everywhere, whatever you are working on

- Never restart the brain from an agent's own command (the agent runs inside
  it), and never restart the user's running brain without asking: it cuts off
  every agent's turn.
- Never test on the user's running brain or send test prompts to his agents.
  Start a second one in its own folder and port (`brain/CLAUDE.md` says how).
- Never answer an approval or a package for the user.
- A headset build is installed with `node tools/push.mjs` and nothing else, and
  only when the user has agreed (`body/CLAUDE.md`).
- Several agents work in this folder at once. Commit your own finished work,
  never commit or revert files you did not change, and prefer adding a new file
  over editing a shared one.
- Every new headset feature needs a button a person can find and pinch. A line
  in the command list is not enough.
- Recipes for rooms are data, never code.

## Where the rest is written

This file is kept short on purpose: every agent reads it again with every
reply. The detail is in a `CLAUDE.md` in each folder, which is loaded by itself
when you work on files there. Open the one for the part you are about to touch
before you change it.

| Working on | Read |
|---|---|
| The brain: running it, the agent protocol, teams, the guide, workers and copies, token usage, the fresh start | `brain/CLAUDE.md` |
| The headset app as a whole: Unity, checking it without wearing it, installing a build, the native build and pairing, Desk mode | `body/CLAUDE.md` |
| The headset's interface code: buttons and panels, the dock, controls and shortcuts, how teams are shown, shapes | `body/Assets/Scripts/CLAUDE.md` |
| Rooms, in the headset or in the brain: recipes, the builders, caps, the checks, the photo tool | `body/Assets/Scripts/Rooms/CLAUDE.md` |
| The phone and web app, and the relay | `relay/CLAUDE.md` |
| Counting tokens, saving them, and which model does what | `docs/tokens-and-models.md` |
| The messages between brain and viewers | `docs/protocol.md` |
| Where the rooms work stands and what is next | `docs/rooms-handoff.md`, `docs/rooms-plan.md` |
| Delta-flow: maps of how data moves through a system, the map format, what is next | `docs/delta-flow.md` |

When you learn something the next agent will need, write it in the file for
that folder, not here. Add to this file only what every agent must know.

## Current scope

Claude Code, plus Gemini (through Google's Antigravity CLI) and Kiro (Amazon's,
for its Ergo model) as agents of their own; all three passed the live safety
check on 2026-12-01 (`brain/src/kinds.ts`). Codex comes later. The body shows one 4D shape and
terminal per agent from the brain, with gaze + pinch selection, keyboard prompts,
approvals and sound cues. Desk (passthrough) mode is built but not yet confirmed in the headset.
