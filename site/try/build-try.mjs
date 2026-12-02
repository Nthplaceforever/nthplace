// Builds the demo at /try into site/dist/try, after site/build.mjs has built the home page.
//
//   node site/try/build-try.mjs https://nthplace.com
//
// The demo is the real dashboard, brain/public/index.html, copied as it is.
// Only its head and the top of its body are added to: a title for the site,
// a slim "this is a demo" banner, a few lines of style for small screens, and
// site/try/fakebrain.js inlined before the dashboard's own script. That script
// replaces window.WebSocket with a brain played inside the page, so the page
// needs no PC, makes no network requests and works offline once loaded.
//
// It then adds /try/ to dist/sitemap.xml and dist/llms.txt.
import { existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const site = (process.argv[2] ?? "").replace(/\/+$/, "");
if (!/^https:\/\/[a-z0-9.-]+$/i.test(site)) {
  console.error("Give the site's address, for example:  node site/try/build-try.mjs https://nthplace.com");
  process.exit(1);
}
const dist = join(here, "..", "dist");
if (!existsSync(join(dist, "index.html"))) {
  console.error("Build the home page first: node site/build.mjs " + site);
  process.exit(1);
}

const UPDATED = "2026-12-01";
const REPO = "https://github.com/Nthplaceforever/nthplace";
const TITLE = "Try Nthplace in your browser: a live demo of the agent dashboard";
const DESCRIPTION = "Try the Nthplace dashboard with nothing installed: three scripted AI coding agents (Claude Code, Gemini, Kiro) work, ask for approval, and answer you. Nothing is real; install Nthplace to run your own.";

let page = readFileSync(join(here, "..", "..", "brain", "public", "index.html"), "utf8").replace(/\r\n/g, "\n");
const fake = readFileSync(join(here, "fakebrain.js"), "utf8").replace(/\r\n/g, "\n");
if (fake.includes("</script")) throw new Error("fakebrain.js must not contain a closing script tag");

const must = (what, found) => { if (!found) throw new Error(`brain/public/index.html changed: ${what} was not found, so the demo cannot be built`); };
must("<title>Nthplace</title>", page.includes("<title>Nthplace</title>"));
must("</head>", page.includes("</head>"));
must("<body>", page.includes("<body>"));
must("new WebSocket(", page.includes("new WebSocket("));
// The brain fills in its key when it serves the page; the demo needs none.
page = page.replace(/__NTHPLACE_PAGE_KEY__/g, "demo");

// An empty icon, so the browser does not ask the server for one.
const head = `<link rel="icon" href="data:,">
<meta name="description" content="${DESCRIPTION}">
<link rel="canonical" href="${site}/try/">
<meta property="og:type" content="website">
<meta property="og:title" content="${TITLE}">
<meta property="og:description" content="${DESCRIPTION}">
<meta property="og:url" content="${site}/try/">
<meta property="og:image" content="${site}/library/social-card.jpg">
<meta name="twitter:card" content="summary_large_image">
<style>
  #demo-banner { display: flex; flex-wrap: wrap; align-items: center; gap: 4px 14px; padding: 8px 16px; background: #14202e; border-bottom: 1px solid var(--working); font-size: 13px; }
  #demo-banner b { color: var(--needs_approval); letter-spacing: .06em; }
  #demo-banner a { color: var(--working); }
  #demo-banner .hint { color: var(--dim); }
  /* The link to the brain's other interface leads nowhere on the site. */
  header a[href="/app"] { display: none; }
  header { flex-wrap: wrap; }
  /* The dashboard's card style (.agent) also catches reply lines (.entry.agent),
     which made each reply a screen tall. Undone here for the demo. */
  .entry.agent { display: block; height: auto; min-height: 0; background: none; border: 0; border-radius: 0; }
  @media (max-width: 480px) {
    #agents { grid-template-columns: 1fr; padding: 8px; }
    #add { margin-left: 0; flex-wrap: wrap; }
    #add input { min-width: 0; width: 100%; }
    .agent { height: 78vh; }
  }
</style>
<script>
${fake}</script>
`;
page = page.replace("<title>Nthplace</title>", `<title>${TITLE}</title>`);
page = page.replace("</head>", head + "</head>");
const banner = `<div id="demo-banner" role="note">
  <span><b>DEMO</b> &mdash; nothing here is real. <a href="/#install">Install Nthplace</a> to run your own agents.</span>
  <span class="hint">Try: answer a request with Allow or Deny, or type a prompt to an agent.</span>
  <span><a href="${REPO}">GitHub</a> &middot; <a href="/">nthplace.com</a></span>
</div>`;
page = page.replace("<body>", "<body>\n" + banner);

mkdirSync(join(dist, "try"), { recursive: true });
writeFileSync(join(dist, "try", "index.html"), page);

const sitemapFile = join(dist, "sitemap.xml");
const sitemap = readFileSync(sitemapFile, "utf8");
if (!sitemap.includes(`${site}/try/`)) writeFileSync(sitemapFile, sitemap.replace("</urlset>", `  <url><loc>${site}/try/</loc><lastmod>${UPDATED}</lastmod></url>\n</urlset>`));
const llmsFile = join(dist, "llms.txt");
const llms = readFileSync(llmsFile, "utf8").trimEnd();
if (!llms.includes(`${site}/try/`)) writeFileSync(llmsFile, llms + `\n\n## Demo\n\n- [Try it in the browser](${site}/try/): the real Nthplace dashboard with three scripted demo agents, nothing installed. Nothing in it is real.\n`);
console.log(`built ${join(dist, "try", "index.html")} (the dashboard with the demo brain) and added /try/ to sitemap.xml and llms.txt`);
