// Run with:  npm test   (from the brain folder)
//
// The fresh start (src/fresh.ts): the handoff note the brain writes for an agent
// that has been idle too long to be asked for one. It must carry what the user
// last asked and what the agent last said, leave out the brain's own prompts,
// and stay short.

import { noteFromRecord } from "../src/fresh.ts";

let wrong = 0;
let count = 0;
function check(what, got, expected) {
  count++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n   expected ${JSON.stringify(expected)}\n   got      ${JSON.stringify(got)}`);
}

const record = [
  { kind: "user", text: 'You are the lead of a team inside Nthplace. You do not change files yourself.' },
  { kind: "agent", text: "Ready. What's the goal?" },
  { kind: "user", text: "Make the  rooms menu\nharder to switch by accident." },
  { kind: "thought", text: "thinking about menus" },
  { kind: "tool", text: "", title: "Read RoomsPanel.cs" },
  { kind: "agent", text: "I will hand this to one worker." },
  { kind: "user", text: "[decide r12] menu asks: npm test\nAnswer @allow r12, @deny r12 <why>, or @ask r12." },
  { kind: "agent", text: "@allow r12" },
  { kind: "user", text: "[report] menu finished. Two-step menu built." },
  { kind: "system", text: "Allowed by the lead: npm test" },
  { kind: "user", text: "Also keep the phone app in step." },
  { kind: "agent", text: "The menu is built and waiting in a package.\n\nI still need your word on the phone app." },
  { kind: "user", text: "A note from the Claude Code session at the user's desk, not a goal: stay off these files." },
  { kind: "user", text: "   " },
];
const note = noteFromRecord(record, ["menu was last asked: build the two-step menu; it reported: built, compiled"]).split("\n");
check("it opens with what the user asked", note[0], "The last things the user asked of you, the newest last:");
check("only the user's own asks, flattened to a line each, newest last", note.slice(1, 3), ["- Make the rooms menu harder to switch by accident.", "- Also keep the phone app in step."]);
check("the brain's own prompts are left out", note.some((l) => /You are the lead|\[decide|\[report|A note from/.test(l)), false);
check("then what the agent said last, three at most", note.slice(note.indexOf("The last things you said, the newest last:") + 1, note.indexOf("The last things you said, the newest last:") + 4), ["- I will hand this to one worker.", "- @allow r12", "- The menu is built and waiting in a package. I still need your word on the phone app."]);
check("a lead's workers come last", note.slice(-2), ["Your workers, and what each last did:", "- menu was last asked: build the two-step menu; it reported: built, compiled"]);
check("thoughts, tools and system lines are not in it", note.some((l) => /thinking about menus|RoomsPanel|Allowed by the lead/.test(l)), false);

const long = noteFromRecord([{ kind: "user", text: "x".repeat(5000) }, { kind: "agent", text: "y".repeat(5000) }], []);
check("a long ask and a long reply are cut", [long.split("\n")[1].length, long.split("\n")[4].length], [702, 1202]);
check("no workers, no workers section", long.includes("Your workers"), false);
const empty = noteFromRecord([], []).split("\n");
check("an agent with nothing on record", [empty[1], empty[4]], ["- (nothing is on record)", "- (nothing is on record)"]);
const many = noteFromRecord(Array.from({ length: 9 }, (_, i) => ({ kind: "user", text: "ask " + i })), []).split("\n");
check("the last four asks only", many.slice(1, 5), ["- ask 5", "- ask 6", "- ask 7", "- ask 8"]);

console.log(`${count - wrong} of ${count} fresh start checks correct`);
process.exit(wrong ? 1 : 0);
