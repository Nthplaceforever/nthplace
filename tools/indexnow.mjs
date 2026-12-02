// Tells search engines that take IndexNow (Bing, which ChatGPT and Copilot
// search on, plus Yandex, Seznam and Naver) that the site's pages are new or
// changed, so they are crawled in hours instead of weeks.
//
//   node tools/indexnow.mjs            send every address in the built sitemap
//   node tools/indexnow.mjs --dry      only show what would be sent
//
// Run it after `node tools/publish-site.mjs --domain`, once the site has
// rebuilt (a minute or two): the engine checks that the key file is served at
// https://nthplace.com/<key>.txt. The key lives in site/indexnow/; it is not a
// secret (anyone can read it on the site), it only proves the site is ours.
// It sends page addresses and the key, nothing else.
import { readdirSync, readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const repo = join(dirname(fileURLToPath(import.meta.url)), "..");
const HOST = "nthplace.com";
const dry = process.argv.includes("--dry");

const keyFile = readdirSync(join(repo, "site", "indexnow")).find((n) => /^[a-f0-9]{32}\.txt$/.test(n));
if (!keyFile) {
  console.error("No key in site/indexnow/.");
  process.exit(1);
}
const key = keyFile.replace(/\.txt$/, "");
const sitemap = readFileSync(join(repo, "site", "dist", "sitemap.xml"), "utf8");
const urlList = [...sitemap.matchAll(/<loc>([^<]+)<\/loc>/g)].map((m) => m[1]).filter((u) => new URL(u).host === HOST);
if (!urlList.length) {
  console.error("The built sitemap lists no pages. Build the site first.");
  process.exit(1);
}

const keyUrl = `https://${HOST}/${key}.txt`;
const served = await fetch(keyUrl).then((r) => (r.ok ? r.text() : "")).catch(() => "");
if (served.trim() !== key) {
  console.error(`${keyUrl} does not serve the key yet. Publish the site, wait a minute, and run this again.`);
  process.exit(1);
}

const body = { host: HOST, key, keyLocation: keyUrl, urlList };
console.log(`${urlList.length} addresses:\n  ` + urlList.join("\n  "));
if (dry) process.exit(0);
const res = await fetch("https://api.indexnow.org/indexnow", { method: "POST", headers: { "content-type": "application/json; charset=utf-8" }, body: JSON.stringify(body) });
// 200: taken. 202: taken, the key will be checked later. Anything else is a problem.
console.log(`IndexNow answered ${res.status}${res.status === 200 || res.status === 202 ? " (accepted)" : ": " + (await res.text()).slice(0, 300)}`);
process.exit(res.status === 200 || res.status === 202 ? 0 : 1);
