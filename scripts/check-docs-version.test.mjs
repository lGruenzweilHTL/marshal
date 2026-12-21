import assert from "node:assert/strict";
import { test } from "node:test";
import { checkDocsVersion, readDocsVersion } from "./check-docs-version.mjs";

test("readDocsVersion reads the quoted version key", () => {
  assert.equal(readDocsVersion('title: "Marshal"\nversion: "1.0"\nbaseURL: "/marshal/"\n'), "1.0");
  assert.equal(readDocsVersion("version: 1.1 # comment\n"), "1.1");
  assert.equal(readDocsVersion("version: '2.0'\n"), "2.0");
});

test("readDocsVersion ignores nested version keys", () => {
  assert.equal(readDocsVersion('theme:\n  version: "9.9"\nversion: "1.0"\n'), "1.0");
});

test("readDocsVersion is null without the key", () => {
  assert.equal(readDocsVersion('title: "Marshal"\n'), null);
});

test("a matching version passes", () => {
  assert.equal(checkDocsVersion("1.0", "1.0"), null);
});

test("a mismatch names both values", () => {
  const message = checkDocsVersion("1.0", "1.1");
  assert.match(message, /1\.0/);
  assert.match(message, /1\.1/);
  assert.match(message, /clay\.yaml/);
});

test("a missing docs version fails", () => {
  assert.match(checkDocsVersion(null, "1.0"), /version/);
});
