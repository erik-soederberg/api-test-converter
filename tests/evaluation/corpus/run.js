// The broad measurement: runs analyze, convert and dotnet build on every collection in collections.tsv,
// with the rules only. No requests are sent to any API and no AI is used.
//
// Usage: node tests/evaluation/corpus/run.js
// The collections are downloaded by select.js to artifacts/corpus/files. The results are written to
// artifacts/corpus/results.tsv, and a summary to the terminal.

"use strict";
const { execFile, execFileSync } = require("child_process");
const fs = require("fs");
const path = require("path");
const os = require("os");

const root = path.resolve(__dirname, "../../..");
const files = path.join(root, "artifacts/corpus/files");
const output = path.join(root, "artifacts/corpus/projects");
const results = path.join(root, "artifacts/corpus/results.tsv");
const tool = path.join(root, "src/ApiTestConverter.Cli/bin/Release/net10.0/apitest-converter.dll");
const parallel = Math.max(1, Math.min(4, os.cpus().length - 1));

const run = (command, args, cwd) => new Promise(resolve =>
  execFile(command, args, { cwd, maxBuffer: 1 << 26, env: { ...process.env, DOTNET_CLI_UI_LANGUAGE: "en" } },
    (error, stdout, stderr) => resolve({ code: error ? (error.code ?? 1) : 0, out: stdout + stderr })));

/** The number in a row of the first table of the report, for example "| Converted by rules | 41 | 72 % |". */
const count = (report, row) => Number(new RegExp(`^\\| ${row} +\\| (\\d+)`, "m").exec(report)?.[1] ?? NaN);

/** The reasons in the table "Left as TODO", one per check or other part. */
function reasons(report) {
  const section = report.split("## Left as TODO")[1]?.split("\n## ")[0] ?? "";
  return section.split("\n").filter(line => line.startsWith("| ") && !line.startsWith("| Folder") && !line.startsWith("| ---"))
    .map(line => line.split("|").map(cell => cell.trim()))
    .map(cells => ({ part: cells[cells.length - 3].startsWith("Check:") ? "check" : cells[cells.length - 3], why: cells[cells.length - 2] }));
}

async function measure(row) {
  const file = path.join(files, `${row.blob}.json`);
  const dir = path.join(output, row.id);
  fs.rmSync(dir, { recursive: true, force: true });

  const analyze = await run("dotnet", [tool, "analyze", file], root);
  if (analyze.code !== 0) return { ...row, outcome: "analyze failed", message: firstLine(analyze.out) };

  const convert = await run("dotnet", [tool, "convert", file, "-o", dir], root);
  if (convert.code !== 0) return { ...row, outcome: "convert failed", message: firstLine(convert.out) };

  const build = await run("dotnet", ["build", dir, "--nologo", "-v", "quiet"], root);
  const errors = [...new Set(build.out.match(/error CS\d+[^\r\n]*/g) ?? [])];
  const report = fs.readFileSync(path.join(dir, "conversion-report.md"), "utf8");

  return {
    ...row,
    outcome: build.code === 0 ? "builds" : "does not build",
    message: errors[0] ?? (build.code === 0 ? "" : firstLine(build.out)),
    total: count(report, "Total"),
    rules: count(report, "Converted by rules"),
    todo: count(report, "Left as TODO"),
    reasons: reasons(report),
  };
}

const firstLine = text => text.split("\n").map(l => l.trim()).find(l => /error|exception|unhandled/i.test(l)) ?? text.trim().split("\n")[0] ?? "";

async function main() {
  execFileSync("dotnet", ["build", "src/ApiTestConverter.Cli", "-c", "Release", "--nologo", "-v", "quiet"], { cwd: root, stdio: "inherit" });
  const version = execFileSync("dotnet", [tool, "--version"], { encoding: "utf8" }).trim();

  const [header, ...lines] = fs.readFileSync(path.join(__dirname, "collections.tsv"), "utf8").trim().split("\n");
  const names = header.split("\t");
  const rows = lines.map(line => Object.fromEntries(line.split("\t").map((value, i) => [names[i] === "repository" ? "repo" : names[i], value])));

  const done = [];
  let next = 0;
  await Promise.all(Array.from({ length: parallel }, async () => {
    while (next < rows.length) {
      const row = rows[next++];
      const result = await measure(row);
      done.push(result);
      process.stderr.write(`${done.length}/${rows.length} ${row.id} ${result.outcome}\n`);
    }
  }));
  done.sort((a, b) => a.id.localeCompare(b.id));

  fs.writeFileSync(results, ["id\trepository\toutcome\tchecks\trules\ttodo\tmessage",
    ...done.map(r => [r.id, r.repo, r.outcome, r.total ?? "", r.rules ?? "", r.todo ?? "", (r.message ?? "").replace(/\t/g, " ")].join("\t"))].join("\n") + "\n");

  summarize(done, version);
}

function summarize(done, version) {
  const measured = done.filter(r => Number.isFinite(r.total));
  const sum = key => measured.reduce((s, r) => s + r[key], 0);
  const percent = (part, whole) => whole === 0 ? "-" : `${Math.round(100 * part / whole)} %`;
  const shares = measured.filter(r => r.total > 0).map(r => r.rules / r.total).sort((a, b) => a - b);
  const median = shares.length ? shares[Math.floor(shares.length / 2)] : NaN;

  console.log(`\nVersion: ${version}. Date: ${new Date().toISOString().slice(0, 10)}.`);
  for (const outcome of ["builds", "does not build", "convert failed", "analyze failed"]) {
    console.log(`${outcome}: ${done.filter(r => r.outcome === outcome).length}`);
  }
  console.log(`Checks: ${sum("total")}. By rules: ${sum("rules")} (${percent(sum("rules"), sum("total"))}). Median share per collection: ${percent(median, 1)}.`);

  const tally = {};
  for (const r of measured) for (const { part, why } of r.reasons) {
    for (const reason of why.split(/, (?=[A-Z])/)) tally[`${part}: ${reason}`] = (tally[`${part}: ${reason}`] ?? 0) + 1;
  }
  console.log("\nReasons for TODO (a part can have several):");
  for (const [reason, n] of Object.entries(tally).sort((a, b) => b[1] - a[1])) console.log(`${String(n).padStart(6)}  ${reason}`);

  const failures = done.filter(r => r.outcome !== "builds");
  if (failures.length) {
    console.log("\nNot built:");
    for (const r of failures) console.log(`${r.id} ${r.outcome}: ${r.message.slice(0, 160)}`);
  }
}

main();
