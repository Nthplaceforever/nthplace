// Checks of the agent programs' table (src/kinds.ts) and the spec check that
// keeps untried programs switched off. No agent is started.
import { mkdtempSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { Agent, checkAgentSpec } from "../src/agent.ts";
import { agyIsStrict, isAgentKind, looksSignedOut, MANUAL_MODE, SHOWN_OPTIONS, UNTRIED, USES_TIERS } from "../src/kinds.ts";

let passed = 0, total = 0;
const check = (name, got, want) => {
  total++;
  if (JSON.stringify(got) === JSON.stringify(want)) passed++;
  else console.log(`FAIL ${name}: got ${JSON.stringify(got)}, want ${JSON.stringify(want)}`);
};
const throws = (fn) => { try { fn(); return ""; } catch (e) { return e.message; } };
const folder = mkdtempSync(join(tmpdir(), "nthplace-kinds-"));

check("the three programs are known", ["claude", "gemini", "kiro"].map(isAgentKind), [true, true, true]);
check("anything else is not", ["codex", "", null, "CLAUDE"].map(isAgentKind), [false, false, false, false]);
check("Claude Code is not untried", UNTRIED.has("claude"), false);
check("no program shows its permission mode as an option", Object.values(SHOWN_OPTIONS).flat().some((id) => /^mode$|approval|trust|policy|permission/i.test(id)), false);
check("Claude Code and Gemini are kept in their always-ask mode", [MANUAL_MODE.claude, MANUAL_MODE.gemini], ["default", "default"]);
check("Kiro is held in its plain mode, never autonomous", MANUAL_MODE.kiro, "vibe");
check("no program shows an autopilot or auto option", Object.values(SHOWN_OPTIONS).flat().some((id) => /auto/i.test(id)), false);
{
  const dir = mkdtempSync(join(tmpdir(), "nthplace-agy-"));
  const f = join(dir, "settings.json");
  check("Antigravity without a settings file is refused", typeof agyIsStrict(f), "string");
  writeFileSync(f, JSON.stringify({ toolPermission: "request-review" }));
  check("Antigravity not set to strict is refused", typeof agyIsStrict(f), "string");
  writeFileSync(f, "{ not json");
  check("an unreadable settings file is refused", typeof agyIsStrict(f), "string");
  writeFileSync(f, JSON.stringify({ toolPermission: "strict" }));
  check("Antigravity set to strict is allowed", agyIsStrict(f), true);
}
check("only Claude Code uses the rules, gatekeeper and lead", [USES_TIERS.claude, USES_TIERS.gemini, USES_TIERS.kiro], [true, false, false]);

check("a spec is Claude Code when no program is named", checkAgentSpec("a", folder, []).kind, "claude");
Agent.tryNewKinds = false;
check("all three passed the live check (2026-12-01)", UNTRIED.size, 0);
check("so Kiro and Gemini start without --try-agents", [checkAgentSpec("k", folder, [], "kiro").kind, checkAgentSpec("g", folder, [], "gemini").kind], ["kiro", "gemini"]);
Agent.tryNewKinds = true;
check("an unknown program is refused", throws(() => checkAgentSpec("c", folder, [], "codex")).includes("unknown agent program"), true);
Agent.tryNewKinds = false;

check("a missing sign-in is recognised", ["Gemini API key is missing or not configured.", "Authentication required", "please log in", "not signed in"].map(looksSignedOut), [true, true, true, true]);
check("other failures are not taken for one", ["folder not found", "agent process exited (1)"].map(looksSignedOut), [false, false]);

console.log(`${passed} of ${total} agent program checks correct`);
process.exit(passed === total ? 0 : 1);
