// Run with:  npm test   (from the brain folder)
//
// The gatekeeper (src/gate.ts), the parts that need no model: what it is shown
// for a request, and how strictly its answer is read. Anything that is not
// plainly ALLOW, DENY or LEAD must go to the lead. (test/gatelive.mjs tries
// its judgement on real requests; that calls a model, so it is run by hand.)

import { mkdtempSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

process.env.NTHPLACE_HOME = mkdtempSync(join(tmpdir(), "nebula-gate-test-"));
const { gateAnswer, gatePrompt } = await import("../src/gate.ts");

let wrong = 0;
let count = 0;
function check(what, got, expected) {
  count++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}
const verdict = (text) => gateAnswer(text).verdict;

check("ALLOW alone", gateAnswer("ALLOW"), { verdict: "allow", reason: "" });
check("ALLOW with space and a line break around it", verdict("  ALLOW \n"), "allow");
check("DENY with its reason", gateAnswer("DENY: installing packages is not allowed"), { verdict: "deny", reason: "installing packages is not allowed" });
check("LEAD with its reason", gateAnswer("LEAD: I cannot see what the script does"), { verdict: "lead", reason: "I cannot see what the script does" });
check("LEAD with no reason", verdict("LEAD:"), "lead");
// Everything else goes to the lead: never guessed at, never allowed.
check("nothing", verdict(""), "lead");
check("lower case", verdict("allow"), "lead");
check("ALLOW with a reason after it", verdict("ALLOW: looks fine"), "lead");
check("ALLOW with words after it", verdict("ALLOW this one"), "lead");
check("a sentence that contains the word", verdict("I would ALLOW this."), "lead");
check("two lines, the first ALLOW", verdict("ALLOW\nALLOW"), "lead");
check("an explanation and then ALLOW", verdict("It only runs tests.\nALLOW"), "lead");
check("DENY with no reason", verdict("DENY"), "lead");
check("DENY with an empty reason", verdict("DENY:   "), "lead");
check("markdown around it", verdict("**ALLOW**"), "lead");
check("a long reason is cut", gateAnswer("DENY: " + "x".repeat(900)).reason.length, 300);

const prompt = gatePrompt({ worker: "api", folder: "C:\\work\\api", task: "Add a login\n route.", title: "npm test", toolKind: "execute", detail: "npm test" });
check("what it is shown", prompt.split("\n"), ["Worker: api", "Its folder: C:\\work\\api", "Its task: Add a login route.", "Request (execute): npm test", "In full:", "npm test", "", "One line: ALLOW, or DENY: reason, or LEAD: reason."]);
const long = gatePrompt({ worker: "w", folder: "f", task: "t".repeat(5000), title: "c".repeat(5000), toolKind: null, detail: "d".repeat(5000) });
check("a long task, title and command are cut, and said to be", [long.length < 2700, (long.match(/\[cut\]/g) || []).length], [true, 3]);
check("no task on record", gatePrompt({ worker: "w", folder: "f", task: "", title: "x", toolKind: null, detail: "x" }).split("\n")[2], "Its task: (not on record)");

console.log(`${count - wrong} of ${count} gatekeeper checks correct`);
process.exit(wrong ? 1 : 0);
