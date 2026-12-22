// Docs-version gate: the `version` label in clay.yaml must be the newest supported API version as major.minor.
// The app version plays no part.
//
// Usage: node scripts/check-docs-version.mjs [--api-version <x.y>]
// Without --api-version it asks the app: `dotnet run --project src/Marshal.Api -- --print-api-version`
// (CI passes the value from the built image or binary).

import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";

/** The top-level `version:` value of a clay.yaml text, or null. */
export function readDocsVersion(text) {
  const match = /^version:\s*(?:"([^"]*)"|'([^']*)'|([^\s#]+))/m.exec(text);
  return match ? (match[1] ?? match[2] ?? match[3]) : null;
}

/** null when the versions match, otherwise the message to print. */
export function checkDocsVersion(docsVersion, apiVersion) {
  if (docsVersion === null) return `clay.yaml has no top-level 'version' key; set it to the API version "${apiVersion}".`;
  if (docsVersion === apiVersion)
    return null;
  return `clay.yaml version is "${docsVersion}" but the newest API version is "${apiVersion}". Set version: "${apiVersion}" in clay.yaml.`;
}

function main(argv) {
  const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");
  let apiVersion;
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === "--api-version" && argv[i + 1]) apiVersion = argv[++i];
    else {
      console.error("Usage: node scripts/check-docs-version.mjs [--api-version <x.y>]");
      return 2;
    }
  }
  apiVersion ??= execFileSync("dotnet", ["run", "--project", "src/Marshal.Api", "--", "--print-api-version"], { cwd: root, encoding: "utf8", stdio: ["ignore", "pipe", "inherit"] })
    .trim().split("\n").pop();

  const message = checkDocsVersion(readDocsVersion(readFileSync(resolve(root, "clay.yaml"), "utf8")), apiVersion);
  if (message) {
    console.error(`error: ${message}`);
    return 1;
  }
  console.log(`Docs version ${apiVersion} matches the API version.`);
  return 0;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) process.exitCode = main(process.argv.slice(2));
