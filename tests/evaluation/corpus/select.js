// Selects public Postman collections from GitHub for the broad measurement, and writes the list to
// collections.tsv. The files themselves are only saved in artifacts/corpus, not in the repository.
//
// Usage: node tests/evaluation/corpus/select.js [number of collections, default 100]
// Needs the GitHub CLI (gh), signed in. GitHub's search changes over time, so the list that this script
// writes is what makes the measurement repeatable, not the script itself.
//
// The rules, decided before the measurement:
// - A file named *postman_collection*.json that contains a check (pm.test or tests["..."]).
// - Postman format v2.0 or v2.1, with at least 3 requests and at least 1 check in a test script.
// - Not a fork. At most one collection per repository and per API server, because many public collections
//   are exercises against the same few practice APIs.
// - The order of the candidates is shuffled with a fixed seed, and they are taken in that order.

"use strict";
const { execFileSync } = require("child_process");
const fs = require("fs");
const path = require("path");

const wanted = Number(process.argv[2] ?? 100);
const root = path.resolve(__dirname, "../../..");
const files = path.join(root, "artifacts/corpus/files");
const list = path.join(__dirname, "collections.tsv");
const seed = 20261226;

// The search only gives 1000 results for each query, so the files are searched for in size ranges.
const sizes = ["1000..4000", "4000..8000", "8000..15000", "15000..30000", "30000..60000", "60000..300000"];
const queries = [
  ...sizes.map(size => `"pm.test" extension:json filename:postman_collection size:${size}`),
  `"tests[" extension:json filename:postman_collection`,
];
const pagesPerQuery = 2;

const gh = args => JSON.parse(execFileSync("gh", ["api", ...args], { encoding: "utf8", maxBuffer: 1 << 28 }));
const sleep = ms => Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);

function search() {
  const found = new Map();
  for (const q of queries) {
    for (let page = 1; page <= pagesPerQuery; page++) {
      const result = gh(["-X", "GET", "search/code", "-f", `q=${q}`, "-f", "per_page=100", "-f", `page=${page}`]);
      for (const item of result.items) {
        if (!item.repository.fork && !found.has(item.repository.full_name)) {
          found.set(item.repository.full_name, { repo: item.repository.full_name, path: item.path, blob: item.sha });
        }
      }
      process.stderr.write(`search: ${found.size} repositories\n`);
      sleep(7000); // The search allows 10 requests a minute.
      if (result.items.length < 100) break;
    }
  }
  return [...found.values()].sort((a, b) => a.repo.localeCompare(b.repo));
}

// mulberry32: the same seed gives the same order.
function shuffle(items) {
  let state = seed;
  const random = () => {
    state |= 0; state = (state + 0x6d2b79f5) | 0;
    let t = Math.imul(state ^ (state >>> 15), 1 | state);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
  for (let i = items.length - 1; i > 0; i--) {
    const j = Math.floor(random() * (i + 1));
    [items[i], items[j]] = [items[j], items[i]];
  }
  return items;
}

function download(candidate) {
  const file = path.join(files, `${candidate.blob}.json`);
  if (!fs.existsSync(file)) {
    const blob = gh([`repos/${candidate.repo}/git/blobs/${candidate.blob}`]);
    fs.writeFileSync(file, Buffer.from(blob.content, "base64"));
  }
  return fs.readFileSync(file, "utf8").replace(/^\uFEFF/, "");
}

/** Requests, checks and the API server of a collection, or the reason why it is not used. */
function describe(text) {
  let collection;
  try { collection = JSON.parse(text); } catch { return { reason: "not JSON" }; }
  if (!/v2\.[01]/.test(collection?.info?.schema ?? "")) return { reason: "not format v2.0 or v2.1" };

  const variables = Object.fromEntries((collection.variable ?? []).map(v => [v.key, String(v.value ?? "")]));
  let requests = 0, checks = 0, server = null;
  const scripts = node => (node.event ?? []).filter(e => e.listen === "test").map(e => [].concat(e.script?.exec ?? []).join("\n"));
  const walk = node => {
    for (const script of scripts(node)) checks += (script.match(/pm\.test\s*\(|\btests\s*\[/g) ?? []).length;
    for (const item of node.item ?? []) {
      if (item.request) {
        requests++;
        const url = typeof item.request.url === "string" ? item.request.url : item.request.url?.raw ?? "";
        server ??= serverOf(url, variables);
      }
      walk(item);
    }
  };
  walk(collection);

  if (requests < 3) return { reason: "fewer than 3 requests" };
  if (checks === 0) return { reason: "no check in a test script" };
  return { requests, checks, server };
}

/** The host of a URL, with {{variables}} replaced by the collection's values. Null if it is not known. */
function serverOf(url, variables) {
  const resolved = url.replace(/\{\{([^}]+)\}\}/g, (all, name) => variables[name] ?? all);
  const match = /^(?:https?:\/\/)?([^/{}?#]+\.[^/{}?#]+)/i.exec(resolved.trim());
  return match ? match[1].toLowerCase().replace(/^www\./, "") : null;
}

fs.mkdirSync(files, { recursive: true });
const candidates = shuffle(search());
const chosen = [], servers = new Set(), skipped = {};

for (const candidate of candidates) {
  if (chosen.length === wanted) break;
  let info;
  try { info = describe(download(candidate)); } catch (e) { info = { reason: "could not be downloaded" }; }
  if (!info.reason && info.server && servers.has(info.server)) info = { reason: "same API server as an earlier one" };
  if (info.reason) { skipped[info.reason] = (skipped[info.reason] ?? 0) + 1; continue; }
  if (info.server) servers.add(info.server);
  chosen.push({ ...candidate, ...info });
}

const rows = chosen.map((c, i) =>
  [String(i + 1).padStart(3, "0"), c.repo, c.path, c.blob, c.server ?? "", c.requests, c.checks].join("\t"));
fs.writeFileSync(list, ["id\trepository\tpath\tblob\tserver\trequests\tchecks", ...rows].join("\n") + "\n");

console.log(`Candidates: ${candidates.length}. Chosen: ${chosen.length}. Seed: ${seed}. Date: ${new Date().toISOString().slice(0, 10)}.`);
console.log("Skipped:", JSON.stringify(skipped));
