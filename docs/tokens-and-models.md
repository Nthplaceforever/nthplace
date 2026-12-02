# Tokens and models

How Nthplace counts what its agents use, keeps it down, and chooses which model
does what. This was part of `brain/CLAUDE.md`; it is here so that only agents
working on these parts carry it. The research behind the choices (2026-11-30)
is in `~/nebula-research/reports/`.

## Token usage (`brain/src/usage.ts`)

- The report kind `usage` says how many tokens each agent has used, today and in
  all: the dashboard's Usage button, and "Tokens used" in the headset's command
  list. It reads the agent program's own conversation files
  (`~/.claude/projects/<folder>/<session id>.jsonl`), where every reply is
  written with the counts the service reported. It only reads; it costs no
  tokens to ask.
- A reply is several lines in that file, each with the reply's counts so far: it
  is counted once, by its message id, at its largest. Only what was added to a
  file since the last look is read.
- "Written" is output; "new" is input plus input stored for reuse; "reread" is
  input read back from the cache (most of the count, and the cheapest).
- Over time: the report ends with the last 14 days, and the dashboard draws
  them. That part counts every conversation kept for the project's folders:
  today's agents, earlier ones, and Claude Code run by hand in the project
  folder ("at the desk"; a session started in another folder is not seen). Each
  day's totals are also kept in `~/.nthplace/usage.json`, because the agent
  program deletes old conversation files.
- Per reply it also keeps how long what was stored is kept (an hour or five
  minutes; the service says, in `cache_creation`) and when the reply was made.
  From those: **cold rebuilds** (a reply that stored most of a conversation of
  60k or more again, because its stored copy had run out or was thrown away),
  counted per agent and at the top; today's new tokens by how long they are
  kept; and whether an agent is warm now (`isWarm`: it replied within the time
  its conversation is kept, less a margin).
- What the counts mean in cost, at list prices (research of 2026-11-30, in
  `~/nebula-research/reports/`): a reread token is the cheapest there is, about
  1/200 of a written one and 1/80 of one stored for an hour on Fable 5.2. So
  95% rereads is not where the cost is. The dear replies are cold rebuilds and
  long written answers. How a subscription weighs any of it is not published.
- **The plan's meter** (`brain/src/meter.ts`). The agent program answers
  "/usage" with the plan's own meter (percent of the week's limit, all models
  and the top model) without a model call. The brain runs `meter.ts` as a
  program of its own 90 seconds after it starts and then every hour: it reads
  the meter and adds a reading to `~/.nthplace/meter.json`, beside the running
  totals of every kind of token in every conversation file on the PC, by model
  family. The usage report starts with where the meter stands and what went
  with the points it has moved. The point: nobody publishes how a subscription
  weighs written, stored and reread tokens, and one reply is far too small to
  move a whole-percent weekly meter, so the weights have to come from many
  readings. A brain started with `NTHPLACE_HOME` (a test brain) or `--no-meter`
  takes none. `/context` sent the same way gives a session's baseline by part.
- **The cache timer** (`brain/src/cache.ts`, the user's idea). Viewers are sent
  a `cache` message for each agent: how long ago it last replied, how long its
  conversation is kept stored (60 or 5 minutes), and how large it is. They count
  down from there. The dashboard shows it as a line on each card: dim while
  stored, amber in the last ten minutes of a conversation of 60k or more, red
  once it has run out ("the next prompt stores all of it again; a fresh start
  costs nothing extra now"). The headset shows it at the end of the line under
  each terminal (`AgentOptions.cs`): "300k, 42 min left" or "300k, COLD: fresh
  start first". Sent when a turn ends, on connecting, and every five minutes.
- Not counted: money. Not in the phone app yet.

## The other programs' usage (checked 2026-12-01, one prompt each)

What each program reports, and what is counted (`usage.ts`, checked by
`test/usagekinds.test.mjs`):

- **Antigravity (agy 1.5.21, kind `gemini`)** reports tokens three ways. Over
  ACP: `usage_update` session updates (`{"used": 9415, "size": 1048576}`, the
  context and its window), and `usage` on the `session/prompt` answer:
  `{"inputTokens": 9392, "outputTokens": 23, "cachedReadTokens": 0,
  "cachedWriteTokens": 0, "thoughtTokens": 21, "totalTokens": 9415}` (output
  includes thinking; total is input + output). In its own transcript, per model
  step: `{"type": "PLANNER_RESPONSE", "model": "gemini-4-neon-high",
  "created_at": ..., "input_tokens": 2398, "cache_read_tokens": 7377,
  "output_tokens": 61}`, where `input_tokens` leaves out what was read from the
  cache. The transcript is what is counted (kept on disk, per step, with model
  and time), the same way as Claude Code's file: written = output, new =
  input, reread = cache read. Gemini fills its cache at no charge and reports
  no stored tokens, so it has no cold rebuilds and no cache timer.
- **Kiro (3.8.1)** reports **no token counts** anywhere: none on the prompt
  answer, no `usage_update`, none in `~/.kiro`. It reports credits, its plan's
  unit: over ACP as `session_info_update` with `_meta.kiro.kind
  "turn_completion"` (`promptTurnSummaries: [{"unit": "credit", "usage":
  0.0175}]`) and `"session_usage"` (running total), and in
  `messages.jsonl` as `usage_summary` lines with the same summaries and the
  turn's `requestIds` (one per model call). Context is a percent
  (`contextUsage.usagePercentage`), with a token breakdown of the context's
  parts over ACP only. Counted: credits today and in all, model calls as
  replies, and the context percent. Its tokens show as "not reported" and it
  is left out of token totals.
- So a side-by-side in tokens can compare Claude Code and Gemini; Kiro can
  only be compared in its credits, replies and context percent.

## Saving tokens: the fresh start (`brain/src/fresh.ts`, `Agent.fresh`)

- Measured on 2026-11-30: almost all tokens are rereading. Every reply reads the
  agent's whole conversation again, so a lead at 300k context reads 300k for a
  one-line "@allow". 69% of the lead's tokens went to such clerical turns. A
  new conversation starts at about 45k. Reading is cheap while the stored copy
  is fresh; the cost is in the reply that comes after it has run out, which
  stores all 300k again.
- **A fresh start** ends an agent's conversation and begins a new one in the
  same folder with the same model. Files, commits and copies are untouched.
  - Any agent, by hand (dashboard: Fresh start on its card; message
    `fresh_start`). The new conversation starts from a handoff note; a lead gets
    its brief again. Refused while the agent or its workers are busy. Who writes
    the note depends on whether the agent is warm:
    - warm (it replied within the hour): it is asked for a note of up to 300
      words. One more cheap reply.
    - cold: asking it would be the very rebuild this avoids, so the brain writes
      the note from the record (`noteFromRecord`: the user's last four asks, the
      agent's last three replies, and for a lead each worker's last task and
      report). No tokens are spent on the old conversation. The note is thinner
      than one the agent writes, and the new conversation is told so.
    `how: "ask"` or `"record"` in the message forces one or the other.
  - Workers, by themselves, between tasks: when a worker's context is over
    `freshAbove` tokens (`~/.nthplace/team.json`, default 120000, 0 for never) it
    is given a fresh start before its next task, and the task comes with a
    reminder of its last three tasks and reports (`recall` in `team.ts`). No
    extra reply is spent. So a lead's task must be complete in itself.
- Tried for real on a throwaway brain: an agent kept a fact across a fresh start
  through its own note, and again through a note made from the record; a worker
  got a new conversation and the reminder between two tasks and did both.
- So the cheapest moment for a fresh start is when an agent has already gone
  cold: nothing is left to lose, and the usage report says so under the agent.
- The usage report says, under an agent over 120k, what a fresh start would
  bring its rereading down to.
- Not built: a fresh start from the headset; doing it for a lead by itself;
  deciding workers' requests in a small separate conversation instead of the
  lead's long one (the next biggest saving).

## What an agent starts with (`sessionMeta` in `brain/src/agent.ts`)

- An agent in Nthplace is **a blank tool for code** (the user's decision,
  2026-11-30: "a blank tool just for VR, so no connectors"). It gets none of the
  user's own Claude Code setup: no personal settings, plugins or skills, no
  connectors (mail, documents, payments), no MCP servers, and only nine tools:
  Bash, Read, Edit, Write, Glob, Grep, TodoWrite, WebFetch, WebSearch. The
  project's own `CLAUDE.md` files and `.claude` settings still load.
- Why it matters twice: an agent here has no business reaching the user's mail,
  and a new conversation went from about 21k tokens to about 9k, which every
  reply rereads and every fresh start stores again. `node test/baseline.mjs`
  measures it by part for several option sets, without spending tokens.
- Things that surprised: taking the user's settings and skills away without
  also naming the tools made the start no smaller, because the agent program
  then loads more of its own tools up front; and `skills: []` alone made it
  larger. Naming the tools is what shrinks it.
- A conversation is compacted by the agent program above 150k tokens
  (`autoCompactWindow`, the user's choice), where the default on the newest
  models is about 967k. It is the backstop; the fresh start is the better tool.
- The ask rules now travel in `options.settings`, not as a `--settings`
  argument. **After any change to these options, run the safety check**: on a
  second brain, an agent that is not in its own copy must still ask before a
  Write and before a Bash command, and a refusal must leave no file.
- `--full-agents` on the brain's command line gives agents the user's whole
  setup back.

## Choosing models

- **Roles.** A lead plans on the top model (Fable) at high effort: splitting a
  goal well is where it pays, and Anthropic's own guidance is that most of the
  gain is already there at high. Workers run on Sonnet at medium. The
  gatekeeper runs on Sonnet at low.
- **The lead says how hard a task is** (`readLevel`, `levelChoice` and `feed`
  in `team.ts`): `@task api (easy): ...` or `@task api (hard): ...`, with
  nothing for ordinary work. Easy is the workers' model at low effort; hard is
  Opus at high. `levels` in `~/.nthplace/team.json` changes what each means, for
  example `{ "hard": { "model": "fable", "effort": "high" } }`. A new worker
  starts on what its first task calls for. An existing worker is made ready
  between tasks: a change of effort is just set (it keeps the stored
  conversation on these models); a change of model starts a new conversation
  with the reminder of its last tasks, because in another model the whole
  conversation would be stored again. Tried for real: a hard task ran on Opus
  5.5 at High, the easy one after it on Sonnet 5.5 at Low in a new
  conversation, and both were done.
- **The Fable watch** (`brain/src/models.ts`). The plan has a weekly limit of
  its own for the top model. When the meter's latest reading puts it at or
  over `fableLimit` (75, the user's choice, unless changed), each lead on the top model, or on the
  account's default, is moved to `fallback` (Opus) at a quiet moment: idle,
  none of its workers busy. It is moved back when the reading is more than ten
  points under the limit, which in practice is after the weekly reset. A lead
  with a conversation of 60k or more gets a fresh start at the same time. The
  user is told each time. Settings and which leads were moved are in
  `~/.nthplace/models.json`; `"fableLimit": 0` switches the watch off. It looks
  every five minutes and acts only on a reading less than three hours old.
  Tried for real with a meter file that said 85%, then 5%.
- A change of model inside a conversation stores all of it again in the new
  model. That is why both of the above start a new conversation for anything
  long, and why the gatekeeper is a conversation of its own and not a cheaper
  model inside the lead's.
