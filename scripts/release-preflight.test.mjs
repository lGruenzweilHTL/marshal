import assert from "node:assert/strict";
import { test } from "node:test";
import { changelogSection, checkRelease, readVersion } from "./release-preflight.mjs";

const props = (version) => `<Project>\n  <PropertyGroup>\n    <!-- note -->\n    <Version>${version}</Version>\n  </PropertyGroup>\n</Project>\n`;

const changelog = `# Changelog

## [Unreleased]

- next thing

## [0.2.0] - 2026-12-20

### Added

- Thing A

### Fixed

- Thing B

## [0.1.0] - 2026-12-17

- First
`;

test("readVersion parses SemVer x.y.z", () => {
  assert.deepEqual(readVersion(props("0.2.0")), { version: "0.2.0", minor: "0.2" });
  assert.deepEqual(readVersion(props("12.34.56")), { version: "12.34.56", minor: "12.34" });
});

for (const bad of ["1.0", "1.0.0-rc.1", "v1.0.0", "1.0.0.0", ""]) {
  test(`readVersion rejects '${bad}'`, () => assert.throws(() => readVersion(props(bad)), /SemVer|Version/));
}

test("readVersion fails when the property is missing", () => {
  assert.throws(() => readVersion("<Project/>"), /<Version>/);
});

test("changelogSection returns the text up to the next heading", () => {
  assert.equal(changelogSection(changelog, "0.2.0"), "### Added\n\n- Thing A\n\n### Fixed\n\n- Thing B");
});

test("changelogSection returns the last section to the end", () => {
  assert.equal(changelogSection(changelog, "0.1.0"), "- First");
});

test("changelogSection is null for a missing or empty version", () => {
  assert.equal(changelogSection(changelog, "0.3.0"), null);
  assert.equal(changelogSection(changelog, "0.2"), null);
  assert.equal(changelogSection("## [0.3.0] - x\n\n## [0.2.0]\n- a", "0.3.0"), "");
});

test("checkRelease passes for a new version with a changelog section", () => {
  const result = checkRelease({ props: props("0.2.0"), changelog, tagExists: () => false });
  assert.deepEqual(result.errors, []);
  assert.equal(result.version, "0.2.0");
  assert.equal(result.minor, "0.2");
  assert.match(result.notes, /Thing A/);
});

test("checkRelease fails when the tag exists", () => {
  const tags = [];
  const result = checkRelease({ props: props("0.1.0"), changelog, tagExists: (tag) => (tags.push(tag), true) });
  assert.deepEqual(tags, ["v0.1.0"]);
  assert.equal(result.errors.length, 1);
  assert.match(result.errors[0], /v0\.1\.0 already exists/);
});

test("checkRelease names the missing changelog heading", () => {
  const result = checkRelease({ props: props("0.3.0"), changelog, tagExists: () => false });
  assert.equal(result.errors.length, 1);
  assert.match(result.errors[0], /## \[0\.3\.0\]/);
});

test("checkRelease reports an empty changelog section", () => {
  const result = checkRelease({ props: props("0.3.0"), changelog: "## [0.3.0] - x\n\n## [0.2.0]\n- a", tagExists: () => false });
  assert.match(result.errors.join("\n"), /empty/);
});

test("checkRelease reports both problems", () => {
  const result = checkRelease({ props: props("0.1.0"), changelog: "# x", tagExists: () => true });
  assert.equal(result.errors.length, 2);
});

test("checkRelease reports an unparsable version without checking the tag", () => {
  const result = checkRelease({ props: props("1.0"), changelog, tagExists: () => assert.fail("no tag lookup") });
  assert.equal(result.errors.length, 1);
});
