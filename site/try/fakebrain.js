// The brain, played inside the page, for the demo at nthplace.com/try.
//
// The demo page is the real dashboard (brain/public/index.html, copied as it is
// by site/try/build-try.mjs). This file is loaded before the dashboard's own
// script and puts a stand-in in place of window.WebSocket, so the dashboard
// "connects" to three scripted agents that speak docs/protocol.md. Nothing
// here uses the network: no requests, no analytics, nothing stored. It works
// offline once the page is loaded.
//
// What it plays: a snapshot of three agents (Claude Code, Gemini, Kiro), each
// working through scripted tasks with thinking, tool calls, file edits and test
// runs, and now and then asking for an approval that waits for the visitor:
// Allow lets it carry on, Deny makes it change course. A typed prompt gets a
// scripted answer that says plainly it is a demo. What needs a real PC (adding
// agents, rooms, restart, settings) answers with a friendly "not in the demo".
//
// It can also be run under node for a smoke test (site/try/smoke.mjs):
// everything is reached through `globalThis`, and timers are the only clock.
(function () {
  "use strict";
  const g = typeof window !== "undefined" ? window : globalThis;
  const INSTALL = "https://github.com/Nthplaceforever/nthplace";
  const DEMO = "This is a demo agent; install Nthplace to run real ones (" + INSTALL + ").";

  // ---- the made-up world -------------------------------------------------------
  const modelOptions = (model) => [
    { id: "model", name: "Model", value: model, label: model === "opus" ? "Opus 5.5" : "Sonnet 5.5", choices: [{ value: "sonnet", name: "Sonnet 5.5", description: "Fast and efficient" }, { value: "opus", name: "Opus 5.5", description: "Most capable" }] },
    { id: "effort", name: "Effort", value: "medium", label: "Medium", choices: [{ value: "low", name: "Low", description: "" }, { value: "medium", name: "Medium", description: "" }, { value: "high", name: "High", description: "" }] },
  ];
  const geminiOptions = () => [
    { id: "model", name: "Model", value: "gemini-4-neon", label: "Gemini 4 Neon", choices: [{ value: "gemini-4-neon", name: "Gemini 4 Neon", description: "" }, { value: "gemini-4-carbon", name: "Gemini 4 Carbon", description: "" }] },
  ];

  let entry = 100;
  let approvalSeq = 1;
  const agents = new Map(); // name -> agent record as in a snapshot, plus private fields
  function makeAgent(name, kind, cwd, options, history) {
    const output = history.map(([k, text, title, status]) => ({ id: entry++, kind: k, text: text || "", title: title || "", status: status || "" }));
    const a = { name, kind, cwd, state: "done", detail: "", approvals: [], output, options };
    Object.defineProperty(a, "run", { value: { gen: 0, waiting: null, taskAt: 0 }, enumerable: false, writable: true });
    agents.set(name, a);
    return a;
  }
  function reset() {
    agents.clear();
    makeAgent("frontend", "claude", "C:\\code\\shop-web", modelOptions("sonnet"), [
      ["system", "Demo agent. Its project, files and commands are made up."],
      ["user", "the checkout button is hard to find on phones"],
      ["agent", "I made it full width below 600px and moved it above the order summary."],
      ["tool", "", "Edit src/components/Checkout.tsx", "completed"],
      ["tool", "", "npm test -- Checkout", "completed"],
      ["agent", "Done. 14 tests pass."],
    ]);
    makeAgent("api", "gemini", "C:\\code\\shop-api", geminiOptions(), [
      ["system", "Demo agent. Its project, files and commands are made up."],
      ["user", "orders over $500 should need a second check"],
      ["agent", "Added a review flag to large orders in src/orders/create.ts, with a test."],
    ]);
    makeAgent("tests", "kiro", "C:\\code\\shop-web", [], [
      ["system", "Demo agent. Its project, files and commands are made up."],
      ["agent", "Ready."],
    ]);
  }

  // Each agent works through its tasks in turn, then starts over.
  // A step is [what, ...]: say (agent text, streamed), think, tool (title, ms, ok),
  // ask (an approval: title, toolKind, input, then what to do if allowed / denied), wait (ms).
  const TASKS = {
    frontend: [
      {
        prompt: "add a dark mode toggle to the header",
        steps: [
          ["think", "The header lives in Header.tsx. Colours are CSS variables in theme.css, so dark mode can be one class on <html>."],
          ["tool", "Read src/components/Header.tsx", 900],
          ["tool", "Read src/styles/theme.css", 700],
          ["say", "I'll add a toggle button to the header and a dark set of the colour variables. The choice is remembered in localStorage."],
          ["ask", "Edit src/styles/theme.css", "edit", { file_path: "C:\\code\\shop-web\\src\\styles\\theme.css", old_string: ":root {\n  --bg: #ffffff;\n  --text: #1a1a1a;\n}", new_string: ":root {\n  --bg: #ffffff;\n  --text: #1a1a1a;\n}\n:root.dark {\n  --bg: #121212;\n  --text: #ececec;\n}" },
            [["tool", "Edit src/styles/theme.css", 600], ["tool", "Edit src/components/Header.tsx", 900], ["tool", "npm test -- Header", 2600], ["say", "Done. The header has a moon/sun button; dark colours come from :root.dark. 9 tests pass, including a new one for the toggle."]],
            [["say", "Understood, I won't touch theme.css. I'll keep the dark colours inside Header.module.css instead, so nothing global changes."], ["tool", "Edit src/components/Header.module.css", 900], ["say", "Done that way. The toggle only darkens the header for now; say if you want the whole page."]]],
        ],
      },
      {
        prompt: "the product grid jumps when images load",
        steps: [
          ["think", "Layout shift: the images have no size until they load. aspect-ratio on the card image fixes it."],
          ["tool", "Search \"<img\" in src/components", 800],
          ["say", "The grid's images have no width or height, so each one pushes the row down when it arrives. Reserving the space with aspect-ratio fixes it."],
          ["tool", "Edit src/components/ProductCard.tsx", 900],
          ["tool", "npm run build", 2800],
          ["say", "Done. Cards keep a 4:3 box while the picture loads; the build is clean."],
        ],
      },
    ],
    api: [
      {
        prompt: "add a /health endpoint with a test",
        steps: [
          ["think", "Routes are registered in src/server.ts. A health check should answer fast and not touch the database."],
          ["tool", "Read src/server.ts", 800],
          ["tool", "Write src/routes/health.ts", 900],
          ["tool", "Write test/health.test.ts", 800],
          ["say", "Added GET /health, which answers {\"ok\":true} without touching the database. Now I'd like to run the tests."],
          ["ask", "npm test", "execute", { command: "npm test", description: "Run the API's test suite" },
            [["tool", "npm test", 3000], ["say", "All 41 tests pass, the new health test among them. Ready for review."]],
            [["say", "OK, no test run. I checked the route by reading it over instead: it is registered before the auth middleware, so a load balancer can reach it. Please run npm test yourself before merging."]]],
        ],
      },
      {
        prompt: "log how long each request takes",
        steps: [
          ["think", "A small middleware with process.hrtime, logged at info level. No new package needed."],
          ["tool", "Write src/middleware/timing.ts", 900],
          ["tool", "Edit src/server.ts", 700],
          ["say", "Each request now logs its method, path, status and milliseconds, e.g. \"GET /orders 200 34ms\"."],
        ],
      },
    ],
    tests: [
      {
        prompt: "find out why checkout.test.ts fails now and then",
        steps: [
          ["tool", "Read test/checkout.test.ts", 900],
          ["think", "It awaits a fixed 200 ms timeout before checking the total. On a slow run the total isn't there yet."],
          ["say", "Found it: the test waits a fixed 200 ms for the cart total. On a slow run the total arrives later and the test fails. I'll wait for the total to appear instead."],
          ["ask", "Run npx vitest run test/checkout.test.ts --repeat 20", "execute", { command: "npx vitest run test/checkout.test.ts --repeat 20", description: "Run the checkout test 20 times to confirm the fix" },
            [["tool", "Edit test/checkout.test.ts", 800], ["tool", "npx vitest run test/checkout.test.ts --repeat 20", 3400], ["say", "Fixed. 20 runs in a row pass, where before about 1 in 6 failed."]],
            [["say", "No problem, I won't run it 20 times. I've made the fix (wait for the total instead of 200 ms) and left the repeat run for you: npx vitest run test/checkout.test.ts --repeat 20."], ["tool", "Edit test/checkout.test.ts", 800]]],
        ],
      },
      {
        prompt: "check that every page has a test",
        steps: [
          ["tool", "List src/pages", 700],
          ["tool", "List test/pages", 600],
          ["say", "11 of 13 pages have a test. Missing: Wishlist and OrderHistory. Want me to write those two?"],
        ],
      },
    ],
  };
  // When each agent first starts work, in ms after connecting; spread so they do not all ask at once.
  const START = { frontend: 2500, api: 9000, tests: 16000 };
  const REST = 14000; // pause between tasks

  // ---- the socket the dashboard gets ------------------------------------------
  const sockets = new Set();
  function broadcast(m) {
    const text = JSON.stringify(m);
    for (const s of sockets) s._deliver(text);
  }
  function snapshot() {
    return { type: "snapshot", protocol: 1, agents: [...agents.values()].map((a) => ({ name: a.name, kind: a.kind, cwd: a.cwd, state: a.state, detail: a.detail, approvals: a.approvals, output: a.output, options: a.options })) };
  }

  function setState(a, state, detail) {
    a.state = state; a.detail = detail || "";
    broadcast({ type: "state", agent: a.name, state, detail: a.detail || null, approvals: a.approvals, ts: Date.now() });
  }
  function newEntry(a, kind, fields) {
    const e = { id: entry++, kind, text: "", title: "", status: "" };
    a.output.push(e);
    if (a.output.length > 500) a.output.shift();
    update(a, e, fields);
    return e;
  }
  function update(a, e, fields) {
    if (fields.text) e.text += fields.text;
    if (fields.title) e.title = fields.title;
    if (fields.status) e.status = fields.status;
    broadcast({ type: "output", agent: a.name, entryId: e.id, kind: e.kind, ...fields, ts: Date.now() });
  }

  // ---- running the scripts ------------------------------------------------------
  class Stopped extends Error {}
  const sleep = (a, gen, ms) => new Promise((resolve, reject) => setTimeout(() => (a.run.gen === gen ? resolve() : reject(new Stopped())), ms));
  async function stream(a, gen, kind, text) {
    const words = text.split(/(?<= )/);
    const e = newEntry(a, kind, { text: words.shift() });
    while (words.length) {
      await sleep(a, gen, 40 + Math.random() * 60);
      update(a, e, { text: words.splice(0, 2 + Math.floor(Math.random() * 3)).join("") });
    }
  }
  async function tool(a, gen, title, ms, ok) {
    setState(a, "working", title);
    const e = newEntry(a, "tool", { title, status: "pending" });
    await sleep(a, gen, 250);
    update(a, e, { status: "in_progress" });
    await sleep(a, gen, ms || 800);
    update(a, e, { status: ok === false ? "failed" : "completed" });
  }
  function ask(a, gen, title, toolKind, input) {
    const id = "a" + approvalSeq++;
    a.approvals = [{ id, toolCallId: "demo_" + id, title, toolKind, input: JSON.stringify(input, null, 2), options: [{ optionId: "allow-once", name: "Allow", kind: "allow_once" }, { optionId: "reject", name: "Deny", kind: "reject_once" }] }];
    setState(a, "needs_approval", "asks: " + title);
    return new Promise((resolve, reject) => { a.run.waiting = { id, gen, resolve, reject }; });
  }
  async function runSteps(a, gen, steps) {
    for (const step of steps) {
      const [what] = step;
      if (what === "say") { setState(a, "working", "writing"); await stream(a, gen, "agent", step[1]); }
      else if (what === "think") { setState(a, "working", "thinking"); await stream(a, gen, "thought", step[1]); }
      else if (what === "tool") await tool(a, gen, step[1], step[2], step[3]);
      else if (what === "wait") await sleep(a, gen, step[1]);
      else if (what === "ask") {
        const allowed = await ask(a, gen, step[1], step[2], step[3]);
        newEntry(a, "system", { text: allowed ? "Allowed: " + step[1] : "Denied: " + step[1] });
        setState(a, "working", allowed ? "carrying on" : "changing course");
        await sleep(a, gen, 600);
        await runSteps(a, gen, allowed ? step[4] : step[5]);
      }
      await sleep(a, gen, 350 + Math.random() * 400);
    }
  }
  async function runTask(a, gen, task) {
    newEntry(a, "user", { text: task.prompt });
    setState(a, "working", "thinking");
    await sleep(a, gen, 900);
    await runSteps(a, gen, task.steps);
    setState(a, "done", "");
    cacheFor(a, 0);
  }
  // The agent's scripted life: rest, take the next task, repeat, until stopped
  // (a cancel or the visitor's own prompt), after which it starts again later.
  function schedule(a, delay) {
    const gen = ++a.run.gen;
    a.run.waiting = null;
    (async () => {
      try {
        await sleep(a, gen, delay);
        for (;;) {
          const list = TASKS[a.name];
          if (!list) return;
          const task = list[a.run.taskAt++ % list.length];
          await runTask(a, gen, task);
          await sleep(a, gen, REST + Math.random() * 6000);
        }
      } catch (e) {
        if (!(e instanceof Stopped)) throw e;
      }
    })();
  }

  // A prompt typed by the visitor: a scripted answer that says it is a demo.
  function replyTo(text) {
    const t = text.toLowerCase();
    let plan;
    if (/\btest|fail|flaky|bug|fix|error|broken/.test(t)) plan = ["Reproduce it with the failing test or a new one.", "Read the code on that path and find the cause.", "Fix it, then run the tests again and show you the result."];
    else if (/\bstyle|css|color|colour|layout|design|page|button|header|ui\b/.test(t)) plan = ["Find the components and styles involved.", "Make the change, asking you before each file edit.", "Build the app and describe what changed on screen."];
    else if (/\bdoc|readme|explain|what|how|why\b/.test(t)) plan = ["Read the relevant code.", "Answer you here, pointing at the files and lines it found."];
    else plan = ["Read the code around it.", "Make the change, asking before each edit or command.", "Run the tests and report back."];
    return "This is a demo agent, so I can't really do \"" + text.replace(/\s+/g, " ").slice(0, 120) + "\".\n\nA real agent here would:\n" + plan.map((p, i) => (i + 1) + ". " + p).join("\n") + "\n\nInstall Nthplace to run real ones: " + INSTALL;
  }
  function prompted(a, text) {
    if (a.state === "working" || a.state === "needs_approval") return { error: a.name + " is busy. Wait for it to finish, or press Stop." };
    const gen = ++a.run.gen;
    a.run.waiting = null;
    (async () => {
      try {
        newEntry(a, "user", { text });
        setState(a, "working", "thinking");
        await sleep(a, gen, 700);
        await stream(a, gen, "thought", "The visitor asked something new. This agent is scripted, so it can only say what a real one would do.");
        await sleep(a, gen, 500);
        setState(a, "working", "writing");
        await stream(a, gen, "agent", replyTo(text));
        setState(a, "done", "");
        cacheFor(a, 0);
        await sleep(a, gen, REST * 2);
        schedule(a, 0);
      } catch (e) {
        if (!(e instanceof Stopped)) throw e;
      }
    })();
    return null;
  }

  // ---- other messages: reports, the review queue, rooms, settings ---------------
  const SETTINGS = [
    { key: "distance", group: "Layout", label: "Distance to the agents", unit: "m", min: 0.8, max: 2.5, step: 0.05, value: 1.3 },
    { key: "height", group: "Layout", label: "Height of the terminals", unit: "m", min: 0.6, max: 1.6, step: 0.05, value: 1.05 },
    { key: "spread", group: "Layout", label: "Spread between agents", unit: "°", min: 20, max: 50, step: 1, value: 32 },
    { key: "terminalSize", group: "Terminals", label: "Terminal size", unit: "%", min: 70, max: 160, step: 5, value: 100 },
    { key: "selectedSize", group: "Terminals", label: "Size of the selected terminal", unit: "%", min: 100, max: 160, step: 5, value: 125 },
    { key: "hoverAngle", group: "Selection", label: "How close you must look to highlight", unit: "°", min: 6, max: 25, step: 1, value: 13 },
    { key: "volume", group: "Sound", label: "Volume", unit: "%", min: 0, max: 100, step: 5, value: 100 },
  ];
  const settingsMsg = () => ({ type: "settings", settings: SETTINGS, texts: [{ key: "projectsFolder", group: "Projects", label: "Folder for new projects", hint: "empty: where most of your projects are", value: "" }] });
  const ROOMS = [
    { id: "nebula", name: "Nebula", description: "A glowing cloud of gas around you.", source: "builtin", ok: true, problem: "", cost: 16 },
    { id: "deep-field", name: "Deep Field", description: "Thousands of far galaxies.", source: "builtin", ok: true, problem: "", cost: 12 },
    { id: "stars", name: "Stars", description: "A plain starry night.", source: "builtin", ok: true, problem: "", cost: 6 },
    { id: "silver-lattice", name: "Silver Lattice", description: "Endless silver frames, lit from within.", source: "builtin", ok: true, problem: "", cost: 22 },
  ];
  function cacheFor(a, idleSeconds) {
    broadcast({ type: "cache", agent: a.name, idleSeconds: a.kind === "claude" ? idleSeconds : -1, keptMinutes: 60, context: a.kind === "claude" ? 38000 + a.output.length * 900 : 0 });
  }

  const readable = (input) => {
    try {
      const v = JSON.parse(input);
      if (v.command) return "$ " + v.command + (v.description ? "\n\n" + v.description : "");
      const out = [v.file_path || "", ""];
      if (v.old_string) out.push(...v.old_string.split("\n").map((l) => "- " + l));
      if (v.new_string || v.content) out.push(...(v.new_string || v.content).split("\n").map((l) => "+ " + l));
      return out.join("\n");
    } catch { return input || ""; }
  };
  function reviewCards() {
    const cards = [];
    for (const a of agents.values()) for (const ap of a.approvals) {
      cards.push({ id: "r:" + a.name + ":" + ap.id, kind: "request", agent: a.name, project: a.cwd.split("\\").pop(), title: ap.title,
        summary: ["This agent works in your main code, so it asks about every change."], summaryBy: "request",
        files: [], moreFiles: 0, added: 0, removed: 0, tests: "none", testsLine: "", risks: [], detail: readable(ap.input),
        approvalId: ap.id, allowId: "allow-once", denyId: "reject" });
    }
    return cards;
  }

  function usageText() {
    const lines = ["DEMO NUMBERS: made up for this page.", "", "Today: 412k tokens in 38 replies", "Agents now running: 3", ""];
    lines.push("frontend: today 214k, all time 3.1M, 19 replies, context 21% full, Sonnet 5.5");
    lines.push("api (Gemini): today 158k, all time 1.4M, 12 replies, context 9% full, Gemini 4 Neon");
    lines.push("tests (Kiro): tokens not reported, 4.2 credits today, context 6% full");
    lines.push("", "BY PROGRAM (side by side)", "Claude Code: 214k today", "Gemini: 158k today", "Kiro: 4.2 credits today (tokens not reported)");
    return lines.join("\n");
  }
  function usageDays() {
    const days = [];
    const now = new Date();
    const pad = (n) => String(n).padStart(2, "0");
    const sizes = [180, 320, 260, 90, 410, 350, 412];
    for (let i = 6; i >= 0; i--) {
      const d = new Date(now.getFullYear(), now.getMonth(), now.getDate() - i);
      const k = sizes[6 - i] * 1000;
      days.push({ day: d.getFullYear() + "-" + pad(d.getMonth() + 1) + "-" + pad(d.getDate()), replies: Math.round(k / 11000), written: Math.round(k * 0.08), fresh: Math.round(k * 0.22), reread: Math.round(k * 0.7), who: { frontend: Math.round(k * 0.52), api: Math.round(k * 0.38), tests: Math.round(k * 0.1) } });
    }
    return { today: days[6].day, days };
  }
  function awayText(seconds) {
    const mins = Math.max(1, Math.round(seconds / 60));
    const rows = [];
    for (const a of agents.values()) {
      if (a.state === "needs_approval") rows.push(["needs", a.name, "Asks to: " + (a.approvals[0] ? a.approvals[0].title : "something"), "", ""]);
    }
    for (const a of agents.values()) {
      if (a.state === "done") {
        const last = [...a.output].reverse().find((e) => e.kind === "agent");
        rows.push(["finished", a.name, last ? last.text.split("\n")[0].slice(0, 90) : "Done.", "", "just now"]);
      }
    }
    for (const a of agents.values()) if (a.state === "working") rows.push(["working", a.name, a.detail || "working", "", "1 min"]);
    const count = (k, word) => { const n = rows.filter((r) => r[0] === k).length; return n ? n + " " + word : ""; };
    const sum = [count("needs", "needs you"), count("finished", "finished"), count("working", "still working")].filter(Boolean).join(", ") || "nothing new";
    return [["away", "", mins + " min", sum, ""], ...rows].map((r) => r.join("\t")).join("\n");
  }

  const NOT_HERE = {
    add_agent: "Adding agents is not in the demo: real agents run on your own PC. Install Nthplace to start your own.",
    remove_agent: "Removing agents is not in the demo. The three here are scripted.",
    restart_brain: "There is no brain to restart in the demo: it is a script in this page.",
    new_project: "Making projects is not in the demo: they are folders on your own PC.",
    fresh_start: "A fresh start is not in the demo. With real agents it saves tokens on long conversations.",
    set_lead: "Teams are not in the demo. With real agents a lead hands tasks to workers and brings you one package.",
    guide: "The guide is not in the demo. With Nthplace installed it helps you pick a project and start agents.",
    make_room: "Making rooms is not in the demo: an agent on your PC writes the room, and the headset shows it.",
    keep_room: "Rooms are not in the demo.",
    discard_room: "Rooms are not in the demo.",
    remove_room: "Built-in rooms cannot be removed, and rooms are not in the demo.",
    set_setting: "Settings change the headset's layout and sound; not in the demo.",
    reset_settings: "Settings are not in the demo.",
    pair_answer: "There is no headset to pair in the demo.",
    package_answer: "There is no package waiting in the demo.",
  };

  function handle(sock, m) {
    const reply = (x) => sock._deliver(JSON.stringify(x));
    const a = typeof m.agent === "string" ? agents.get(m.agent) : null;
    if (m.type === "prompt" && a && typeof m.text === "string") {
      const r = prompted(a, m.text.trim().slice(0, 2000));
      if (r) reply({ type: "error", agent: a.name, message: r.error });
    } else if (m.type === "approval" && a) {
      const w = a.run.waiting;
      const ap = a.approvals.find((x) => x.id === m.approvalId);
      if (!w || !ap || w.id !== m.approvalId) return reply({ type: "error", agent: a.name, message: "That request is no longer waiting." });
      a.approvals = [];
      a.run.waiting = null;
      if (w.gen === a.run.gen) w.resolve(m.optionId === "allow-once");
    } else if (m.type === "cancel" && a) {
      if (a.state !== "working" && a.state !== "needs_approval") return;
      const w = a.run.waiting;
      a.run.gen++;
      a.run.waiting = null;
      a.approvals = [];
      if (w) w.reject(new Stopped());
      newEntry(a, "system", { text: "Stopped. (In the demo it picks up its next task in a while.)" });
      setState(a, "idle", "cancelled");
      schedule(a, REST * 2);
    } else if (m.type === "set_option" && a) {
      if (a.state === "working" || a.state === "needs_approval") return reply({ type: "error", agent: a.name, message: a.name + " is busy; change its options when it is done." });
      const o = a.options.find((x) => x.id === m.id);
      const c = o && o.choices.find((x) => x.value === m.value);
      if (!c) return reply({ type: "error", agent: a.name, message: "Unknown option." });
      o.value = c.value; o.label = c.name;
      broadcast({ type: "options", agent: a.name, options: a.options });
      newEntry(a, "system", { text: o.name + " set to " + c.name + ". (Demo: the script does not change.)" });
    } else if (m.type === "review") {
      reply({ type: "review", cards: reviewCards() });
    } else if (m.type === "report") {
      if (m.kind === "usage") {
        reply({ type: "report", kind: "usage", title: "Tokens used", text: usageText() });
        reply({ type: "report", kind: "usage_data", title: "Tokens used", text: JSON.stringify(usageDays()) });
      } else if (m.kind === "away") reply({ type: "report", kind: "away", text: awayText(typeof m.away_seconds === "number" ? m.away_seconds : 1800) });
      else if (m.kind === "projects_folder") reply({ type: "report", kind: "projects_folder", text: "a folder on your own PC (not in the demo)" });
      else if (m.kind === "folders") reply({ type: "report", kind: "folders", text: "shop-web\tC:\\code\\shop-web\tin use\nshop-api\tC:\\code\\shop-api\tin use" });
    } else if (m.type === "watch_room") {
      reply({ type: "rooms", rooms: ROOMS, draft: null });
    } else if (m.type === "get_room") {
      reply({ type: "room_problem", id: m.id, revision: 0, errors: ["Rooms are shown in the headset, not in the demo."] });
    } else if (NOT_HERE[m.type]) {
      reply({ type: "error", message: NOT_HERE[m.type] });
      // A slider that was moved goes back to where it was.
      if (m.type === "set_setting" || m.type === "reset_settings") reply(settingsMsg());
    } else if (m.type === "prompt" || m.type === "approval" || m.type === "cancel" || m.type === "set_option") {
      reply({ type: "error", message: "No agent by that name in the demo." });
    }
  }

  // ---- the stand-in for window.WebSocket ------------------------------------------
  let started = false;
  function start() {
    if (started) return;
    started = true;
    reset();
    for (const a of agents.values()) schedule(a, START[a.name] || 5000);
  }

  class DemoSocket {
    constructor(url) {
      this.url = String(url);
      this.readyState = 0;
      this.protocol = "";
      this.extensions = "";
      this.binaryType = "blob";
      this.bufferedAmount = 0;
      this.onopen = this.onmessage = this.onclose = this.onerror = null;
      this._listeners = {};
      setTimeout(() => {
        if (this.readyState !== 0) return;
        start();
        this.readyState = 1;
        sockets.add(this);
        this._fire("open", {});
        // What the real brain sends a new viewer.
        this._deliver(JSON.stringify(snapshot()));
        this._deliver(JSON.stringify(settingsMsg()));
        this._deliver(JSON.stringify({ type: "team", lead: "", workers: [], teams: [] }));
        this._deliver(JSON.stringify({ type: "rooms", rooms: ROOMS, draft: null }));
        for (const a of agents.values()) cacheFor(a, a.kind === "claude" ? 240 : -1);
      }, 300);
    }
    send(data) {
      if (this.readyState !== 1) return;
      let m;
      try { m = JSON.parse(String(data)); } catch { return; }
      if (!m || typeof m !== "object") return;
      // Answered a moment later, like a real socket.
      setTimeout(() => handle(this, m), 30);
    }
    close() {
      if (this.readyState >= 2) return;
      this.readyState = 3;
      sockets.delete(this);
      // The dashboard reconnects on close; that is fine, it gets a fresh snapshot.
      setTimeout(() => this._fire("close", { code: 1000, reason: "", wasClean: true }), 0);
    }
    addEventListener(type, fn) { (this._listeners[type] = this._listeners[type] || []).push(fn); }
    removeEventListener(type, fn) { this._listeners[type] = (this._listeners[type] || []).filter((f) => f !== fn); }
    _fire(type, ev) {
      ev.type = type; ev.target = this;
      const own = this["on" + type];
      if (typeof own === "function") own.call(this, ev);
      for (const fn of this._listeners[type] || []) fn.call(this, ev);
    }
    _deliver(text) {
      if (this.readyState !== 1) return;
      // Each message on its own turn of the event loop, as a socket delivers them.
      setTimeout(() => { if (this.readyState === 1) this._fire("message", { data: text }); }, 0);
    }
  }
  DemoSocket.CONNECTING = 0; DemoSocket.OPEN = 1; DemoSocket.CLOSING = 2; DemoSocket.CLOSED = 3;
  Object.assign(DemoSocket.prototype, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
  g.WebSocket = DemoSocket;

  // The dashboard asks the PC for its pairing details; in the demo there is no PC,
  // so the request is refused here and never reaches the network.
  const realFetch = g.fetch;
  g.fetch = function (input, init) {
    const url = typeof input === "string" ? input : input && input.url;
    if (typeof url === "string" && /^\/?pairing\b/.test(url.replace(/^https?:\/\/[^/]+/, ""))) return Promise.reject(new Error("not in the demo"));
    return realFetch ? realFetch.call(this, input, init) : Promise.reject(new Error("no fetch"));
  };
  g.NthplaceDemo = { agents, TASKS, replyTo };
})();
