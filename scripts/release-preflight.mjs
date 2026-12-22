// Release preflight: reads the app version from Directory.Build.props and stops a release that would be wrong.
//
// Usage: node scripts/release-preflight.mjs [--notes <file>] [--no-remote]
// Fails (exit 1) when <Version> is not SemVer x.y.z, when tag v<version> exists (locally or on origin), or when
// CHANGELOG.md has no non-empty `## [<version>]` section. On success it prints `version=`, `minor=` and writes the
// section to --notes. Inside GitHub Actions the same values go to $GITHUB_OUTPUT (`version`, `minor`, `notes_file`).

import { execFileSync } from "node:child_process";
import { appendFileSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

/** The version in `<Version>` of Directory.Build.props, as x.y.z and x.y. Throws when missing or not SemVer x.y.z. */
export function readVersion(propsText) {
  const match = /<Version>\s*([^<]*?)\s*<\/Version>/.exec(propsText);
  if (!match) throw new Error("No <Version> in Directory.Build.props.");
  const parts = /^(\d+)\.(\d+)\.(\d+)$/.exec(match[1]);
  if (!parts) throw new Error(`<Version> '${match[1]}' is not SemVer x.y.z (pre-release and build suffixes are not released).`);
  return { version: match[1], minor: `${parts[1]}.${parts[2]}` };
}

/** The text under `## [<version>]` up to the next `## ` heading, trimmed; null when there is no such heading. */
export function changelogSection(text, version) {
  const lines = text.split(/\r?\n/);
  const start = lines.findIndex((line) => line.startsWith(`## [${version}]`));
  if (start === -1) return null;
  let end = lines.findIndex((line, i) => i > start && line.startsWith("## "));
  if (end === -1) end = lines.length;
  return lines.slice(start + 1, end).join("\n").trim();
}

/** Pure check: `{ errors, version, minor, notes }`. `tagExists(tag)` is looked up only for a valid version. */
export function checkRelease({ props, changelog, tagExists }) {
  const errors = [];
  let parsed;
  try {
    parsed = readVersion(props);
  } catch (error) {
    return { errors: [error.message] };
  }
  const { version, minor } = parsed;
  if (tagExists(`v${version}`)) errors.push(`Tag v${version} already exists. Bump <Version> in Directory.Build.props.`);
  const notes = changelogSection(changelog, version);
  if (notes === null) errors.push(`CHANGELOG.md has no '## [${version}]' heading.`);
  else if (notes === "") errors.push(`The '## [${version}]' section of CHANGELOG.md is empty.`);
  return { errors, version, minor, notes: notes ?? "" };
}

function tagExistsIn(root, remote) {
  return (tag) => {
    if (execFileSync("git", ["tag", "--list", tag], { cwd: root, encoding: "utf8" }).trim() !== "") return true;
    if (!remote) return false;
    return execFileSync("git", ["ls-remote", "--tags", "origin", `refs/tags/${tag}`], { cwd: root, encoding: "utf8", timeout: 60_000 }).trim() !== "";
  };
}

function main(argv) {
  const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");
  let notesFile;
  let remote = true;
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === "--notes" && argv[i + 1]) notesFile = resolve(argv[++i]);
    else if (argv[i] === "--no-remote") remote = false;
    else {
      console.error("Usage: node scripts/release-preflight.mjs [--notes <file>] [--no-remote]");
      return 2;
    }
  }

  const result = checkRelease({
    props: readFileSync(resolve(root, "Directory.Build.props"), "utf8"),
    changelog: readFileSync(resolve(root, "CHANGELOG.md"), "utf8"),
    tagExists: tagExistsIn(root, remote),
  });
  if (result.version) console.log(`version=${result.version}\nminor=${result.minor}`);
  if (result.errors.length > 0) {
    for (const error of result.errors) console.error(`error: ${error}`);
    return 1;
  }
  if (notesFile) writeFileSync(notesFile, result.notes + "\n");
  if (process.env.GITHUB_OUTPUT)
    appendFileSync(process.env.GITHUB_OUTPUT, `version=${result.version}\nminor=${result.minor}\n${notesFile ? `notes_file=${notesFile}\n` : ""}`);
  return 0;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) process.exitCode = main(process.argv.slice(2));
