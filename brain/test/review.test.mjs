// Run with:  npm test   (from the brain folder)
//
// The review queue (src/review.ts), the parts that need no git, agent or model:
// counting changed lines, what is flagged as worth a look, reading a test
// result off a terminal, building the cards, and how strictly the model's two
// summary lines are read.

import { mkdtempSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

process.env.NTHPLACE_HOME = mkdtempSync(join(tmpdir(), "nebula-review-test-"));
const { readable, buildCards, markStatus, parseNumstat, risksFor, summaryAnswer, summaryPrompt, testsFrom } = await import("../src/review.ts");

let wrong = 0;
let count = 0;
function check(what, got, expected) {
  count++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}

// --- counting ---
const stat = parseNumstat("12\t3\tsrc/a.ts\n-\t-\tart/logo.png\n0\t40\told.js\nnot a line\n");
check("numstat: three files", stat, [
  { path: "src/a.ts", added: 12, removed: 3, note: "" },
  { path: "art/logo.png", added: 0, removed: 0, note: "binary" },
  { path: "old.js", added: 0, removed: 40, note: "" },
]);
const marked = markStatus(stat, "M\tsrc/a.ts\nA\tart/logo.png\nD\told.js\n");
check("status: deleted is marked, binary keeps its note", marked.map((f) => f.note), ["", "binary", "deleted"]);
check("status: a rename is found by its new name", markStatus([{ path: "b.ts", added: 1, removed: 1, note: "" }], "R090\ta.ts\tb.ts")[0].note, "renamed");

// --- what is flagged ---
const f = (path, note = "") => ({ path, added: 1, removed: 1, note });
check("nothing stands out in ordinary files", risksFor([f("src/a.ts"), f("README.md")], [], 0), []);
check("a deleted file", risksFor([f("old.js", "deleted")], [], 0), ["Deletes files: old.js"]);
check("agent settings", risksFor([f(".claude/settings.json")], [], 0), ["Changes what agents are told or allowed: .claude/settings.json"]);
check("CLAUDE.md in a folder", risksFor([f("brain/CLAUDE.md")], [], 0).length, 1);
check("package.json", risksFor([f("brain/package.json")], [], 0), ["Changes what gets installed or run: brain/package.json"]);
check("a lock file", risksFor([f("package-lock.json")], [], 0), ["Changes pinned versions: package-lock.json"]);
check("a workflow", risksFor([f(".github/workflows/ci.yml")], [], 0).length, 1);
check("a secret-looking file", risksFor([f(".env.local")], [], 0), ["Touches files that look like secrets: .env.local"]);
check("a script", risksFor([f("Nthplace.cmd")], [], 0), ["Changes scripts that run on this PC: Nthplace.cmd"]);
check("a Windows path is read the same", risksFor([f("brain\\package.json")], [], 0).length, 1);
check("commands are counted", risksFor([], ["npm test", "node x"], 0), ["Runs 2 commands in your main code after merging"]);
check("hidden lines are said", risksFor([], [], 120), ["120 changed lines are not shown here"]);
check("more than three are counted, not listed", risksFor([f("a", "deleted"), f("b", "deleted"), f("c", "deleted"), f("d", "deleted"), f("e", "deleted")], [], 0), ["Deletes files: a, b, c (+2 more)"]);

// --- the test result ---
const tool = (title, status) => ({ id: 1, kind: "tool", text: "", title, status });
check("no test run", testsFrom([tool("Edit src/a.ts", "completed")]).tests, "none");
check("a test that ran", testsFrom([tool("npm test", "completed")]), { tests: "passed", line: "Ran without an error: npm test" });
check("a test that failed", testsFrom([tool("npm test", "failed")]).tests, "failed");
check("the last one counts", testsFrom([tool("npm test", "failed"), tool("Edit a.ts", "completed"), tool("npm test", "completed")]).tests, "passed");
check("and the other way round", testsFrom([tool("npm test", "completed"), tool("npm run check", "failed")]).tests, "failed");
check("editing a test file is not a test run", testsFrom([tool("Edit test/rules.test.mjs", "completed")]).tests, "none");
check("reading one is not either", testsFrom([tool("Read brain/test/x.mjs", "failed")]).tests, "none");
check("one still running is passed over", testsFrom([tool("npm test", "completed"), tool("npm test", "in_progress")]).tests, "passed");
check("what an agent said is not a tool", testsFrom([{ id: 1, kind: "agent", text: "npm test passed" }]).tests, "none");

// --- the model's two lines ---
check("two plain lines", summaryAnswer("Added a login route.\nNot tested against a real database."), ["Added a login route.", "Not tested against a real database."]);
check("bullets and markdown are taken off", summaryAnswer("- **Added** a `login` route.\n- Untested."), ["Added a login route.", "Untested."]);
check("blank lines between are fine", summaryAnswer("\nAdded x.\n\nAffects the dashboard.\n"), ["Added x.", "Affects the dashboard."]);
check("one line is accepted", summaryAnswer("Fixed the scroll."), ["Fixed the scroll."]);
check("a third line is dropped", summaryAnswer("a\nb\nc"), ["a", "b"]);
check("an essay is refused", summaryAnswer("a\nb\nc\nd"), null);
check("nothing is refused", summaryAnswer("  \n"), null);
check("a long line is cut", summaryAnswer("x".repeat(400))[0].length, 140);
const prompt = summaryPrompt({ worker: "api", task: "Add login", commits: ["abc123 api: add login"], files: [f("src/login.ts", "new")], diff: "d".repeat(20000) });
check("the prompt is cut to size and says so", [prompt.length < 8200, prompt.includes("[cut]"), prompt.includes("src/login.ts (+1, -1, new)")], [true, true, true]);

// --- what a request asks for ---
check("a command", readable(JSON.stringify({ command: "npm test", description: "Run the tests" })), "$ npm test\n\nRun the tests");
check("a new file", readable(JSON.stringify({ file_path: "C:\\a\\b.ts", content: "one\ntwo" })), "C:\\a\\b.ts\n\n+ one\n+ two");
check("an edit", readable(JSON.stringify({ file_path: "b.ts", old_string: "x", new_string: "y" })), "b.ts\n\n- x\n+ y");
check("something else is shown as it came", readable('{"pattern":"x"}'), '{"pattern":"x"}');
check("a cut-off preview is shown as it came", readable('{"file_path": "a'), '{"file_path": "a');
check("nothing", readable(null), "");

// --- the cards ---
const options = [{ optionId: "yes", name: "Allow", kind: "allow_once" }, { optionId: "no", name: "Reject", kind: "reject_once" }];
const agents = [
  { name: "solo", cwd: "C:\\code\\shop", approvals: [{ id: "a1", title: "Edit src/cart.ts", toolKind: "edit", input: "+ total", options }], output: [] },
  { name: "lead", cwd: "C:\\code\\app", approvals: [], output: [] },
  { name: "ui", cwd: "C:\\Users\\x\\.nthplace\\work\\ui", home: "C:\\code\\app", approvals: [], output: [tool("npm test", "failed")] },
  { name: "api", cwd: "C:\\Users\\x\\.nthplace\\work\\api", home: "C:\\code\\app", approvals: [], output: [tool("npm test", "completed")] },
];
const pack = {
  id: "p7", lead: "lead", notes: "Login works end to end.\nThe ui tests still fail on Safari.\nMore.", commands: ["npm run build"], state: "waiting", result: "",
  merges: [
    { worker: "ui", branch: "agent/ui", commits: ["1a2b3c4 ui: Add the login form", "5d6e7f8 ui: Style it"], files: ["src/form.tsx"], diff: "+ form\n... 50 more lines not shown" },
    { worker: "api", branch: "agent/api", commits: ["9a9a9a9 api: Add the route"], files: ["src/route.ts", "package.json"], diff: "+ route" },
  ],
};
const changes = (worker) => worker === "ui"
  ? { files: [f("src/form.tsx")], commit: "5d6e7f8" }
  : { files: [{ path: "src/route.ts", added: 40, removed: 2, note: "new" }, f("package.json")], commit: "9a9a9a9" };
const summary = (key) => (key === "agent/api@9a9a9a9" ? ["Added the login route.", "Touches package.json."] : null);
const cards = buildCards({ agents, packages: [pack], changes, summary });

check("order: the request, each worker, then the package", cards.map((c) => c.id), ["r:solo:a1", "w:p7:ui", "w:p7:api", "p:p7"]);
check("request: who, what, and how to answer", [cards[0].agent, cards[0].project, cards[0].title, cards[0].approvalId, cards[0].allowId, cards[0].denyId, cards[0].detail], ["solo", "shop", "Edit src/cart.ts", "a1", "yes", "no", "+ total"]);
check("request from the main code says why it asks", cards[0].summary[0].includes("main code"), true);
check("work without a written summary falls back to its commits", [cards[1].summaryBy, cards[1].summary], ["commits", ["Add the login form", "1 file changed in 2 commits."]]);
check("work with one uses it", [cards[2].summaryBy, cards[2].summary], ["model", ["Added the login route.", "Touches package.json."]]);
check("a failed test leads the flags, and hidden lines are said", cards[1].risks, ["Its last test command failed", "50 changed lines are not shown here"]);
check("totals per worker", [cards[2].added, cards[2].removed, cards[2].files[0].path], [41, 3, "src/route.ts"]);
check("the project is the lead's folder, not the copy", cards[2].project, "app");
check("package: title, the lead's first two lines", [cards[3].title, cards[3].summary, cards[3].summaryBy], ["lead's package: 2 workers, 3 files", ["Login works end to end.", "The ui tests still fail on Safari."], "lead"]);
check("package: totals and the worst test result", [cards[3].added, cards[3].removed, cards[3].tests], [42, 4, "failed"]);
check("package: every worker's flags by name, then its commands", cards[3].risks, ["ui: Its last test command failed", "ui: 50 changed lines are not shown here", "api: Changes what gets installed or run: package.json", "Runs 1 command in your main code after merging"]);
check("package: the commands and the id to answer with", [cards[3].commands, cards[3].packageId], [["npm run build"], "p7"]);
check("an option that would allow always is never offered as allow", buildCards({ agents: [{ name: "s", cwd: "c", approvals: [{ id: "a1", title: "t", toolKind: null, input: null, options: [{ optionId: "always", name: "Always", kind: "allow_always" }] }], output: [] }], packages: [], changes, summary })[0].allowId, undefined);
check("nothing waiting, no cards", buildCards({ agents: [agents[1]], packages: [], changes, summary }), []);
const many = Array.from({ length: 12 }, (_, i) => ({ path: `f${i}.ts`, added: i, removed: 0, note: "" }));
const big = buildCards({ agents, packages: [{ ...pack, merges: [pack.merges[0]] }], changes: () => ({ files: many, commit: "x" }), summary: () => null })[1];
check("many files: the largest eight, the rest counted", [big.files.length, big.files[0].path, big.moreFiles], [8, "f11.ts", 4]);

console.log(`${count - wrong} of ${count} review checks correct`);
process.exit(wrong ? 1 : 0);
