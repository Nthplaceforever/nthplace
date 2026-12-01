// Builds the guides into site/dist/guides, after site/build.mjs has built the home page.
//
//   node site/guides/build-guides.mjs https://nthplace.com
//
// Each guide is written as a plain page here (site/guides/<slug>.html), which is
// also how it is previewed. For the real site each one goes to
// dist/guides/<slug>/index.html, so its address is /guides/<slug>/, with what
// search engines and AI assistants read added to its head:
//
//   - a canonical address and the tags a link preview uses;
//   - structured data: the article (title, dates, publisher), where it sits on
//     the site, its questions and answers taken from its own Questions section,
//     and for the setup guide its steps, taken from its own "Step" headings.
//     Everything in the structured data is read off the page, so the two
//     cannot disagree.
//
// It then adds the guides to dist/sitemap.xml and to dist/llms.txt.
// site/build.mjs and the home page are left alone.
import { copyFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const site = (process.argv[2] ?? "").replace(/\/+$/, "");
if (!/^https:\/\/[a-z0-9.-]+$/i.test(site)) {
  console.error("Give the site's address, for example:  node site/guides/build-guides.mjs https://nthplace.com");
  process.exit(1);
}
const dist = join(here, "..", "dist");
if (!existsSync(join(dist, "index.html"))) {
  console.error("Build the home page first: node site/build.mjs " + site);
  process.exit(1);
}

const PUBLISHED = "2026-12-01";
const UPDATED = "2026-12-01";
const IMAGE = `${site}/library/social-card.jpg`;
const GUIDES = ["claude-code-on-quest-3", "running-several-coding-agents", "coding-in-vr"];

const plain = (html) => html.replace(/<[^>]+>/g, "").replace(/&ldquo;|&rdquo;|&quot;/g, '"').replace(/&rsquo;|&lsquo;/g, "'").replace(/&middot;/g, "-").replace(/&gt;/g, ">").replace(/&lt;/g, "<").replace(/&nbsp;/g, " ").replace(/&amp;/g, "&").replace(/\s+/g, " ").trim();
const attr = (s) => s.replace(/&/g, "&amp;").replace(/"/g, "&quot;");
const pick = (html, re) => (html.match(re) ?? [])[1] ?? "";

// Links between guides point at the clean addresses on the real site.
function links(html) {
  let out = html.replace(/href="guide\.css"/g, 'href="/guides/guide.css"');
  for (const slug of GUIDES) out = out.split(`href="${slug}.html"`).join(`href="/guides/${slug}/"`);
  return out;
}

function head(extra, html) {
  return html.replace("</head>", extra + "\n</head>");
}

const listed = [];
mkdirSync(join(dist, "guides"), { recursive: true });
copyFileSync(join(here, "guide.css"), join(dist, "guides", "guide.css"));

for (const slug of GUIDES) {
  const source = readFileSync(join(here, slug + ".html"), "utf8");
  const url = `${site}/guides/${slug}/`;
  const title = plain(pick(source, /<title>([\s\S]*?)<\/title>/));
  const description = pick(source, /<meta name="description" content="([^"]*)">/);
  if (!title || !description) throw new Error(`${slug}: no title or description`);
  const lede = plain(pick(source, /<p class="lede">([\s\S]*?)<\/p>/));

  const faqBlock = pick(source, /<div class="faq">([\s\S]*?)<\/div>/);
  const questions = [...faqBlock.matchAll(/<h3>([\s\S]*?)<\/h3>\s*<p>([\s\S]*?)<\/p>/g)].map((m) => ({ q: plain(m[1]), a: plain(m[2]) }));
  if (questions.length < 3) throw new Error(`${slug}: its Questions section was not found`);

  const data = [
    {
      "@context": "https://schema.org",
      "@type": "Article",
      headline: title,
      description,
      image: IMAGE,
      datePublished: PUBLISHED,
      dateModified: UPDATED,
      author: { "@type": "Organization", name: "Nthplace", url: site + "/" },
      publisher: { "@type": "Organization", name: "Nthplace", url: site + "/" },
      mainEntityOfPage: url,
      about: { "@type": "SoftwareApplication", name: "Nthplace", url: site + "/" },
    },
    {
      "@context": "https://schema.org",
      "@type": "BreadcrumbList",
      itemListElement: [
        { "@type": "ListItem", position: 1, name: "Nthplace", item: site + "/" },
        { "@type": "ListItem", position: 2, name: "Guides", item: site + "/guides/" },
        { "@type": "ListItem", position: 3, name: title, item: url },
      ],
    },
    {
      "@context": "https://schema.org",
      "@type": "FAQPage",
      mainEntity: questions.map(({ q, a }) => ({ "@type": "Question", name: q, acceptedAnswer: { "@type": "Answer", text: a } })),
    },
  ];

  // A guide whose sections are headed "Step 1: ...", "Step 2: ..." also describes itself as steps.
  const steps = [...source.matchAll(/<h2>(Step \d+: [\s\S]*?)<\/h2>([\s\S]*?)(?=<h2>)/g)].map((m) => ({
    name: plain(m[1]).replace(/^Step \d+: /, ""),
    text: [...m[2].matchAll(/<li>([\s\S]*?)<\/li>/g)].map((li) => plain(li[1])).join(" "),
  }));
  if (steps.length >= 2) {
    data.push({
      "@context": "https://schema.org",
      "@type": "HowTo",
      name: title,
      description,
      totalTime: "PT15M",
      tool: ["Meta Quest 3", "Windows PC", "Bluetooth keyboard"].map((name) => ({ "@type": "HowToTool", name })),
      step: steps.map((s, i) => ({ "@type": "HowToStep", position: i + 1, name: s.name, text: s.text, url: `${url}#step-${i + 1}` })),
    });
  }

  let page = links(source);
  // Anchors for the steps, so each one can be linked to.
  let n = 0;
  page = page.replace(/<h2>(Step \d+: )/g, (all, step) => `<h2 id="step-${++n}">${step}`);
  page = head(
    [
      `<link rel="canonical" href="${url}">`,
      `<meta property="og:type" content="article">`,
      `<meta property="og:site_name" content="Nthplace">`,
      `<meta property="og:title" content="${attr(title)}">`,
      `<meta property="og:description" content="${attr(description)}">`,
      `<meta property="og:url" content="${url}">`,
      `<meta property="og:image" content="${IMAGE}">`,
      `<meta property="article:published_time" content="${PUBLISHED}">`,
      `<meta property="article:modified_time" content="${UPDATED}">`,
      `<meta name="twitter:card" content="summary_large_image">`,
      ...data.map((d) => `<script type="application/ld+json">${JSON.stringify(d)}</script>`),
    ].join("\n"),
    page,
  );
  mkdirSync(join(dist, "guides", slug), { recursive: true });
  writeFileSync(join(dist, "guides", slug, "index.html"), page);
  listed.push({ slug, url, title, description, lede, questions, steps: steps.length });
}

// The list of guides.
let index = links(readFileSync(join(here, "index.html"), "utf8"));
index = head(
  [
    `<link rel="canonical" href="${site}/guides/">`,
    `<meta property="og:type" content="website">`,
    `<meta property="og:title" content="Guides | Nthplace">`,
    `<meta property="og:url" content="${site}/guides/">`,
    `<meta property="og:image" content="${IMAGE}">`,
    `<script type="application/ld+json">${JSON.stringify({
      "@context": "https://schema.org",
      "@type": "ItemList",
      name: "Nthplace guides",
      itemListElement: listed.map((g, i) => ({ "@type": "ListItem", position: i + 1, url: g.url, name: g.title })),
    })}</script>`,
  ].join("\n"),
  index,
);
writeFileSync(join(dist, "guides", "index.html"), index);

// The sitemap: the guides after the home page.
const sitemapFile = join(dist, "sitemap.xml");
const sitemap = readFileSync(sitemapFile, "utf8");
const entries = [`${site}/guides/`, ...listed.map((g) => g.url)].map((loc) => `  <url><loc>${loc}</loc><lastmod>${UPDATED}</lastmod></url>`).join("\n");
writeFileSync(sitemapFile, sitemap.replace("</urlset>", entries + "\n</urlset>"));

// llms.txt: each guide with its one-paragraph answer, so an assistant reading
// only this file can still say what each guide says and where it is.
const llmsFile = join(dist, "llms.txt");
const llms = readFileSync(llmsFile, "utf8").trimEnd();
const section = ["", "", "## Guides", "", ...listed.map((g) => `- [${g.title}](${g.url}): ${g.lede}`)].join("\n");
writeFileSync(llmsFile, llms + section + "\n");

for (const g of listed) console.log(`guide ${g.slug}: ${g.questions.length} questions${g.steps ? `, ${g.steps} steps` : ""}`);
console.log(`added ${listed.length} guides and the guides list to ${dist}, sitemap.xml and llms.txt`);
