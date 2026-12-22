import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { test } from "node:test";
import { root } from "./testlib/shell.mjs";

// install.sh and update.sh must run on their own (`curl | sh`), so both carry a copy of what they share; like style.sh and
// health.sh, scripts/hostfacts.sh and scripts/checks.sh are the source and this test keeps the copies equal.
function block(file, name) {
  const begin = `# --- ${name}:begin`;
  const end = `# --- ${name}:end`;
  const text = readFileSync(resolve(root, file), "utf8");
  const from = text.indexOf(begin);
  const to = text.indexOf(end);
  assert.ok(from >= 0 && to > from, `${file} has the ${name} block markers`);
  return text.slice(from, to + end.length);
}

for (const name of ["hostfacts", "checks"]) {
  test(`install.sh and update.sh carry an exact copy of scripts/${name}.sh`, () => {
    const source = block(`scripts/${name}.sh`, name);
    assert.equal(block("install.sh", name), source);
    assert.equal(block("update.sh", name), source);
  });
}
