// Compares the checks that failed in Postman with those that failed in each generated project.
// Reads the faults from standard input and the results from the folder in the first argument.
const fs = require("fs");
const path = require("path");

const work = process.argv[2];
const decode = text => text
  .replace(/&#x([0-9a-f]+);/gi, (_, code) => String.fromCodePoint(parseInt(code, 16)))
  .replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&amp;/g, "&");
const method = request => request.replace(/[^A-Za-z0-9]+/g, "_");

// Newman also lists requests that a script sends (pm.sendRequest), as one more execution of the same item.
function perRequest(executions) {
  const requests = new Map();
  for (const { item, assertions } of executions) {
    if (!requests.has(item.id)) requests.set(item.id, { item, assertions: [] });
    for (const assertion of assertions ?? []) {
      const known = requests.get(item.id).assertions;
      if (!known.some(a => a.assertion === assertion.assertion)) known.push(assertion);
    }
  }
  return [...requests.values()];
}

function failedInPostman(executions) {
  return executions.flatMap(e => e.assertions.filter(a => a.error).map(a => `${e.item.name}: ${a.assertion}`));
}

function failedInProject(file, executions) {
  const results = [...fs.readFileSync(file, "utf8").matchAll(/<UnitTestResult ([^>]*?)(?:\/>|>([\s\S]*?)<\/UnitTestResult>)/g)];
  if (results.length !== executions.length) throw new Error(`${file}: ${results.length} tests, expected ${executions.length}`);

  return results.filter(r => !/outcome="Passed"/.test(r[1])).flatMap(r => {
    const test = /testName="[^"]*\.([^".]+)"/.exec(r[1])[1];
    const execution = executions.find(e => method(e.item.name) === test);
    const message = decode(/<Message>([\s\S]*?)<\/Message>/.exec(r[2])?.[1] ?? "");
    const lines = message.split(/\r?\n/).map(line => line.replace(/^[- ]+/, ""));
    const failed = execution.assertions.filter(a => lines.some(line => line.startsWith(`${a.assertion}: `)));
    // A test can fail outside the checks, for example when the request cannot be sent.
    return failed.length > 0 ? failed.map(a => `${execution.item.name}: ${a.assertion}`) : [`${execution.item.name}: (outside the checks)`];
  });
}

console.log("| Fault in the API | Failed in Postman | Run | Same checks failed |\n| --- | --- | --- | --- |");
for (const line of fs.readFileSync(0, "utf8").trim().split("\n")) {
  const [name, description] = line.split("|");
  const dir = path.join(work, name);
  const executions = perRequest(JSON.parse(fs.readFileSync(path.join(dir, "postman.json"), "utf8")).run.executions);
  const expected = failedInPostman(executions).sort();

  for (const file of fs.readdirSync(dir).filter(f => f.endsWith(".trx")).sort()) {
    const actual = failedInProject(path.join(dir, file), executions).sort();
    const missed = expected.filter(c => !actual.includes(c));
    const extra = actual.filter(c => !expected.includes(c));
    const verdict = missed.length + extra.length === 0
      ? "Yes"
      : [missed.length ? `No, missed: ${missed.join("; ")}` : "", extra.length ? `No, also failed: ${extra.join("; ")}` : ""].filter(Boolean).join(". ");
    console.log(`| ${description} | ${expected.join("; ") || "-"} | ${path.basename(file, ".trx")} | ${verdict} |`);
  }
}
