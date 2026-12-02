// Builds the site for a real web server.
//
//   node site/build.mjs https://nthplace.com
//
// site/index.html is the page's content only (title, styles, body), which is
// also how it is previewed. This wraps it in a full document for the given
// address and writes site/dist/: the page, its pictures, robots.txt,
// sitemap.xml and llms.txt. What search engines and AI assistants read:
//
//   - a title and description that say what Nthplace is in the words people ask
//     with ("AI coding agents in VR", "Claude Code on Meta Quest 3");
//   - structured data: the app itself, and the questions and answers, taken
//     from the page's own Questions section so the two can never disagree;
//   - llms.txt, a plain summary for assistants that read one;
//   - robots.txt that lets every crawler in.
//
// Nothing here invents a fact: every sentence in the output is on the page.
import { cpSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const site = (process.argv[2] ?? "").replace(/\/+$/, "");
if (!/^https:\/\/[a-z0-9.-]+$/i.test(site)) {
  console.error("Give the site's address, for example:  node site/build.mjs https://example.com");
  process.exit(1);
}

const TITLE = "Nthplace: AI coding agents in VR for Meta Quest 3";
const DESCRIPTION = "Nthplace is a free, open-source app that runs AI coding agents such as Claude Code in VR on a Meta Quest 3. See every agent at once and review what each one changed.";
const UPDATED = "2026-12-01";
const REPO = "https://github.com/Nthplaceforever/nthplace";

let page = readFileSync(join(here, "index.html"), "utf8").replace(/\r\n/g, "\n");
// The preview's own head lines are replaced by the real ones below.
page = page.replace(/<title>[\s\S]*?<\/title>\n?/, "").replace(/<meta name="claude:[^>]*>\n?/g, "");
const fonts = (page.match(/<link rel="stylesheet"[^>]*>\n?/) ?? [""])[0];
page = page.replace(fonts, "");
const styleEnd = page.indexOf("</style>") + "</style>".length;
const style = page.slice(0, styleEnd);
const body = page.slice(styleEnd).trim();

const plain = (html) => html.replace(/<[^>]+>/g, "").replace(/&ldquo;|&rdquo;/g, '"').replace(/&middot;/g, "-").replace(/&gt;/g, ">").replace(/&amp;/g, "&").replace(/\s+/g, " ").trim();
const faqBlock = body.slice(body.indexOf('<div class="faq">'), body.indexOf("</section>", body.indexOf('<div class="faq">')));
const questions = [...faqBlock.matchAll(/<h3>([\s\S]*?)<\/h3><p>([\s\S]*?)<\/p>/g)].map((m) => ({ q: plain(m[1]), a: plain(m[2]) }));
if (questions.length < 4) throw new Error("the Questions section was not found on the page");
const define = plain((body.match(/<p class="define">([\s\S]*?)<\/p>/) ?? ["", ""])[1]);
if (!define) throw new Error("the definition paragraph was not found on the page");

const data = [
  {
    "@context": "https://schema.org",
    "@type": "SoftwareApplication",
    name: "Nthplace",
    offers: { "@type": "Offer", price: "0", priceCurrency: "USD" },
    license: "https://opensource.org/license/mit",
    codeRepository: REPO,
    description: define,
    applicationCategory: "DeveloperApplication",
    operatingSystem: "Meta Quest 3 (headset app), Windows (PC companion)",
    url: site + "/",
    dateModified: UPDATED,
  },
  {
    "@context": "https://schema.org",
    "@type": "FAQPage",
    mainEntity: questions.map(({ q, a }) => ({ "@type": "Question", name: q, acceptedAnswer: { "@type": "Answer", text: a } })),
  },
];

const html = `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>${TITLE}</title>
<meta name="description" content="${DESCRIPTION}">
<link rel="canonical" href="${site}/">
<meta property="og:type" content="website">
<meta property="og:title" content="${TITLE}">
<meta property="og:description" content="${DESCRIPTION}">
<meta property="og:url" content="${site}/">
<meta property="og:image" content="${site}/library/social-card.jpg">
<meta property="og:image:width" content="1200">
<meta property="og:image:height" content="630">
<meta name="twitter:card" content="summary_large_image">
<link rel="preconnect" href="https://fonts.googleapis.com">
<link rel="preconnect" href="https://fonts.gstatic.com" crossorigin>
${fonts.trim()}
<style>html{color-scheme:light}body{margin:0}img{max-width:100%}[hidden]{display:none!important}</style>
${style}
${data.map((d) => `<script type="application/ld+json">${JSON.stringify(d)}</script>`).join("\n")}
</head>
<body>
${body}
</body>
</html>
`;

const llms = `# Nthplace

> ${define}

Last updated: ${UPDATED}

## Facts

- What it is: an app for Meta Quest 3, with a companion program for Windows, for running AI coding agents in VR.
- Agents supported: Claude Code, Gemini (through Google's Antigravity CLI) and Kiro. Only a Claude Code agent can lead a team for now. Codex is planned and not built yet.
- What you need: a Meta Quest 3, a Windows PC on the same Wi-Fi, your own Claude subscription, and a Bluetooth keyboard.
- Where agents run: on your own PC, under your own account. Nthplace has no servers that receive your code and sells no tokens.
- Approvals: agents work in their own copies of your code. Merging, installing, deleting and pushing always wait for the user.
- Rooms: type a sentence in the headset and an agent builds the room around you in about a minute.
- Price: free. Open source under the MIT licence.
- Source and download: ${REPO}
- Status: early; the headset app is built from source for now.

## Questions and answers

${questions.map(({ q, a }) => `### ${q}\n${a}`).join("\n\n")}

## Pages

- [Home](${site}/): what Nthplace is, why run coding agents in VR, how it works, changelog, requirements.
`;

const out = join(here, "dist");
rmSync(out, { recursive: true, force: true });
mkdirSync(out, { recursive: true });
cpSync(join(here, "assets"), join(out, "assets"), { recursive: true });
// The headset pictures and clips the page shows (site/library/README.md says how they were made).
cpSync(join(here, "library"), join(out, "library"), { recursive: true, filter: (from) => !from.endsWith(".md") });
writeFileSync(join(out, "index.html"), html);
writeFileSync(join(out, "llms.txt"), llms);
writeFileSync(join(out, "robots.txt"), `User-agent: *\nAllow: /\n\nSitemap: ${site}/sitemap.xml\n`);
writeFileSync(join(out, "sitemap.xml"), `<?xml version="1.0" encoding="UTF-8"?>\n<urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">\n  <url><loc>${site}/</loc><lastmod>${UPDATED}</lastmod></url>\n</urlset>\n`);
console.log(`built ${out} for ${site}: index.html, llms.txt, robots.txt, sitemap.xml, assets (${questions.length} questions in the structured data)`);
