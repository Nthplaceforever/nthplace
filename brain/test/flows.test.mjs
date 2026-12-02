// Run with:  npm test   (from the brain folder)
//
// Delta-flow maps (src/flows.ts): the maps the headset carries are good maps
// with a source for every point and step, and the checker names what is wrong
// with a bad one.

import { readFileSync, readdirSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

const flows = await import("../src/flows.ts");
const here = (p) => fileURLToPath(new URL(p, import.meta.url));

let wrong = 0;
let total = 0;
function check(what, got, expected) {
  total++;
  if (JSON.stringify(got) === JSON.stringify(expected)) return;
  wrong++;
  console.log(`WRONG: ${what}\n  got      ${JSON.stringify(got)}\n  expected ${JSON.stringify(expected)}`);
}

// ---- the maps the headset carries ----
const folder = here("../../body/Assets/Resources/Flows");
const files = readdirSync(folder).filter((f) => f.endsWith(".json")).sort();
check("the headset carries the two famous-event maps", files, ["crowdstrike-2024.json", "knight-2012.json"]);
for (const file of files) {
  const result = flows.checkFlowText(readFileSync(join(folder, file), "utf8"), { sourced: true });
  check(`${file} is a good, sourced map`, result.problems, []);
  check(`${file} has nothing that looks like a slip`, result.warnings, []);
  if (!result.ok) continue;
  check(`${file} is named after its id`, result.flow.id + ".json", file);
  check(`${file} tells a story`, result.flow.steps.length >= 5, true);
  // Every step's last sentence fits under the map: three lines at the size it is drawn.
  check(`${file} has no step too long to show`, result.flow.steps.filter((s) => s.text.length > 400).map((s) => s.title), []);
}

// ---- what the checker refuses ----
const good = () => ({
  format: 1, id: "tiny", name: "Tiny", summary: "Two points.",
  sources: [{ id: "doc", title: "A report", url: "https://example.org/report" }],
  nodes: [
    { id: "a", label: "In", kind: "source", owner: "Us", at: [-0.5, 0.8, 0.2], note: "Where it starts.", cite: "doc" },
    { id: "b", label: "Out", kind: "outcome", owner: "Them", at: [0.5, 0.2, 0.6], note: "Where it ends.", cite: "doc" },
  ],
  links: [{ from: "a", to: "b", label: "data", kind: "data" }],
  steps: [{ title: "It moves", text: "From one to the other.", time: "", cite: "doc", nodes: ["a", "b"], links: ["a>b"] }],
});
const problems = (change, options) => {
  const map = good();
  change(map);
  return flows.checkFlowText(JSON.stringify(map), options).problems;
};
check("the tiny map is good", flows.checkFlowText(JSON.stringify(good()), { sourced: true }), { ok: true, flow: { ...good(), nodes: good().nodes.map((n) => ({ ...n, side: "", files: [], inside: "" })) }, problems: [], warnings: [] });
check("not JSON", flows.checkFlowText("{").ok, false);
check("an unknown field is named", problems((m) => { m.nodes[0].colour = "red"; }), ['nodes[0]: unknown field "colour"']);
check("an unknown kind", problems((m) => { m.nodes[1].kind = "blob"; }), ['node "b".kind: "blob" is not one of source, step, check, store, fault, outcome']);
check("a place outside the box", problems((m) => { m.nodes[0].at = [1.4, 0.5, 0]; }), ['node "a".at: x must be from -1 to 1']);
check("a link to nowhere", problems((m) => { m.links[0].to = "c"; m.steps[0].links = []; }), ['link a>c: there is no point called "c"']);
check("a step that lights a missing link", problems((m) => { m.steps[0].links = ["b>a"]; }), ['steps[0].links: there is no link "b>a" (write it as from>to)']);
check("a lit link needs both its ends lit", problems((m) => { m.steps[0].nodes = ["a"]; }), ['steps[0].links: "a>b" is lit but one of its ends is not in this step\'s nodes']);
check("a source that is not listed", problems((m) => { m.nodes[0].cite = "memo"; }), ['node "a".cite: there is no source called "memo"']);
check("a sourced map needs a source on every point", problems((m) => { m.nodes[0].cite = ""; }, { sourced: true }), ['node "a".cite: is needed']);
check("an unsourced map does not", problems((m) => { m.nodes[0].cite = ""; m.steps[0].cite = ""; }), []);
check("letters the headset cannot draw", problems((m) => { m.steps[0].text = "A dash — here."; }), ["steps[0].text: only plain letters, digits and punctuation can be shown (no accents, dashes or curly quotes)"]);
check("a label too long for its pill", problems((m) => { m.nodes[0].label = "x".repeat(29); }), ['node "a".label: 29 characters, the most is 28']);
check("two points on top of each other", problems((m) => { m.nodes[1].at = [-0.45, 0.75, 0.9]; }), ['nodes "a" and "b": too close together to read (move one at least 0.18 sideways or 0.12 up)']);
check("a side that is not a side", problems((m) => { m.nodes[0].side = "left"; }), ['node "a".side: must be above or below']);
check("a point nothing flows through is only a warning", flows.checkFlowText(JSON.stringify({ ...good(), links: [], steps: [] })).warnings, ['node "a": nothing flows into or out of it', 'node "b": nothing flows into or out of it']);
check("files are kept", flows.checkFlowText(JSON.stringify((() => { const m = good(); m.nodes[0].files = ["brain/src/server.ts", "docs"]; return m; })())).flow.nodes[0].files, ["brain/src/server.ts", "docs"]);
check("a file outside the project", problems((m) => { m.nodes[0].files = ["../secrets.txt"]; }), [`node "a".files[0]: write it from the project's own folder with forward slashes, like src/server.ts`]);
check("a file with a drive letter", problems((m) => { m.nodes[0].files = ["C:/x.txt"]; }), [`node "a".files[0]: write it from the project's own folder with forward slashes, like src/server.ts`]);
check("a point cannot open its own map", problems((m) => { m.nodes[0].inside = m.id; }), ['node "a".inside: a point cannot open the map it is on']);
{
  const top = good(), under = { ...good(), id: "under" }, lost = good();
  top.nodes[0].inside = "under";
  const read = (m) => flows.checkFlowText(JSON.stringify(m)).flow;
  check("levels: the top is the map no point opens", flows.checkFlowLevels([read(top), read(under)]), { problems: [], tops: [top.id] });
  lost.nodes[0].inside = "nowhere";
  check("levels: stepping into a map that is not there", flows.checkFlowLevels([read(lost)]).problems, [`map "${lost.id}", node "a": there is no map called "nowhere" to step into`]);
  const loop = { ...good(), id: "under" };
  loop.nodes[1].inside = top.id;
  check("levels: a loop is refused", flows.checkFlowLevels([read(top), read(loop)]).problems.length, 2);
}

// ---- both sides agree on the caps and kinds ----
const reader = readFileSync(here("../../body/Assets/Scripts/Flow/FlowFile.cs"), "utf8");
const caps = /MostNodes = (\d+), MostLinks = (\d+), MostSteps = (\d+), MostSources = (\d+)/.exec(reader);
check("the headset's caps are the checker's", caps && caps.slice(1).map(Number), [flows.FLOW_CAPS.nodes, flows.FLOW_CAPS.links, flows.FLOW_CAPS.steps, flows.FLOW_CAPS.sources]);
const kinds = /Kinds = \{ ([^}]+) \}/.exec(reader);
check("the headset's kinds are the checker's", kinds && kinds[1].split(",").map((k) => k.trim().replace(/"/g, "")), flows.FLOW_KINDS);

console.log(wrong === 0 ? `flows: all ${total} checks pass` : `flows: ${wrong} of ${total} checks WRONG`);
process.exit(wrong === 0 ? 0 : 1);
