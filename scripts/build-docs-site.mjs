// Builds the whole docs site for GitHub Pages in one folder: the released docs at the root, older API versions
// frozen from their release tags, and the docs of the current commit under /next/ with a banner.
//
// Usage: node scripts/build-docs-site.mjs --out <dir> [--next-ref <ref>] [--cache <dir>] [--no-strict]
// The Pages artifact is <dir>/public. Needs git (full history with tags) and `npx clay-doc@5`.
// Everything is built in temporary git worktrees, so nothing frozen ever lands in the working tree.

import { execFileSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { readDocsVersion } from "./check-docs-version.mjs";

const RELEASE_TAG = /^v(\d+)\.(\d+)\.(\d+)$/;

/** Orders `major.minor` strings numerically. */
export function compareApiVersions(a, b) {
  const [a1, a2] = a.split(".").map(Number);
  const [b1, b2] = b.split(".").map(Number);
  return a1 - b1 || a2 - b2;
}

/** Release tags (`vX.Y.Z`, no pre-releases), newest first. */
export function releaseTags(tagNames) {
  return tagNames
    .filter((name) => RELEASE_TAG.test(name))
    .sort((a, b) => {
      const [a1, a2, a3] = RELEASE_TAG.exec(a).slice(1).map(Number);
      const [b1, b2, b3] = RELEASE_TAG.exec(b).slice(1).map(Number);
      return b1 - a1 || b2 - a2 || b3 - a3;
    });
}

/** The supported and deprecated API versions (`major.minor`) declared in the text of ApiVersions.cs. */
export function apiVersionsIn(text) {
  const named = new Map();
  for (const m of text.matchAll(/ApiVersion\s+(\w+)\s*=\s*new\(\s*(\d+)\s*,\s*(\d+)\s*\)/g)) named.set(m[1], `${m[2]}.${m[3]}`);
  const list = (property) => {
    const m = new RegExp(`${property}\\s*\\{[^}]*\\}\\s*=\\s*\\[([^\\]]*)\\]`).exec(text);
    if (!m) return [];
    return m[1].split(",").map((s) => s.trim()).filter(Boolean).map((name) => {
      const version = named.get(name);
      if (!version) throw new Error(`ApiVersions.cs: '${name}' in ${property} is not a declared ApiVersion.`);
      return version;
    });
  };
  return { supported: list("Supported"), deprecated: list("Deprecated") };
}

/**
 * Which older API versions the site needs, and from which tag.
 * `tags` are release tags, newest first. `newestAt(tag)` is the newest API version a tag shipped.
 * `declaredAt(tag)` is `{supported, deprecated}` at the release. Throws when a version has no tag that shipped it as its newest.
 */
export function planVersions({ tags, newestAt, declaredAt }) {
  if (tags.length === 0) return { release: null, older: [] };
  const release = tags[0];
  const newest = newestAt(release);
  const { supported, deprecated } = declaredAt(release);
  const wanted = [...new Set([...supported, ...deprecated])].filter((v) => v !== newest).sort((a, b) => compareApiVersions(b, a));
  const older = wanted.map((version) => {
    const tag = tags.find((t) => newestAt(t) === version);
    if (!tag) throw new Error(`API version ${version} is supported or deprecated, but no release tag shipped it as its newest version, so its docs cannot be frozen.`);
    return { version, tag };
  });
  return { release, older };
}

/** The script of the /next/ banner: a status bar outside the app root, so client-side navigation never removes it. */
export function bannerScript(nextBase, releasedBase) {
  const code = `(function () {
  var NEXT = ${JSON.stringify(nextBase)}, RELEASED = ${JSON.stringify(releasedBase)};
  function build() {
    if (document.getElementById("marshal-next-banner")) return;
    var de = location.pathname.indexOf(NEXT + "de/") === 0 || location.pathname === NEXT + "de";
    var bar = document.createElement("div");
    bar.id = "marshal-next-banner";
    bar.setAttribute("role", "status");
    bar.style.cssText = "position:fixed;left:0;right:0;bottom:0;z-index:60;padding:.5rem 1rem;text-align:center;font:600 .875rem/1.4 system-ui,sans-serif;background:#FFE8A3;color:#3B2A00;border-top:1px solid #E5C55A";
    var link = document.createElement("a");
    link.style.cssText = "color:inherit;text-decoration:underline;margin-left:.5rem";
    link.textContent = de ? "Zur veröffentlichten Version" : "Go to the released docs";
    function target() {
      var path = location.pathname;
      if (path.indexOf(NEXT) === 0) path = RELEASED + path.slice(NEXT.length);
      return path + location.search + location.hash;
    }
    function update() { link.href = target(); }
    ["mouseover", "focus", "touchstart", "mousedown", "contextmenu"].forEach(function (name) { link.addEventListener(name, update); });
    update();
    bar.appendChild(document.createTextNode(de ? "Nicht veröffentlicht: Diese Dokumentation beschreibt den Stand von master." : "Unreleased: these docs describe master."));
    bar.appendChild(link);
    document.body.appendChild(bar);
  }
  if (document.body) build(); else document.addEventListener("DOMContentLoaded", build);
})();`;
  return code;
}

/** The head.yaml of the /next/ build: asset links moved under the /next/ base, and the banner script added. */
export function nextHeadYaml(headText, releasedBase, nextBase) {
  const links = headText.split(releasedBase).join(nextBase);
  const yaml = `${links.trimEnd()}\n\n# Added for the /next/ build by scripts/build-docs-site.mjs\nscript:\n  - code: ${JSON.stringify(bannerScript(nextBase, releasedBase))}\n`;
  if (/^script:/m.test(links)) throw new Error("head.yaml already has a script list; the /next/ banner cannot be added to it.");
  return yaml;
}

function sh(command, args, options = {}) {
  return execFileSync(command, args, { encoding: "utf8", stdio: ["ignore", "pipe", "inherit"], ...options });
}

/** The default tools: real git, and Clay through npx with its output shown. */
export function systemTools() {
  return {
    git: (args, cwd) => sh("git", args, { cwd }).trim(),
    clay: (args, { cwd, env }) => execFileSync("npx", ["clay-doc@5", ...args], { cwd, env: { ...process.env, ...env }, stdio: "inherit" }),
  };
}

function readOptional(git, ref, path, cwd) {
  try {
    return git(["show", `${ref}:${path}`], cwd);
  } catch {
    return null;
  }
}

/** Builds the site into `<out>/public`; returns what it did, for tests and the log. */
export function buildDocsSite({ root, out, nextRef = "HEAD", cacheDir, strict = true, tools = systemTools(), log = console.log }) {
  const { git, clay } = tools;
  const work = mkdtempSync(join(tmpdir(), "marshal-docs-"));
  const worktrees = [];
  const addWorktree = (ref, name) => {
    const dir = join(work, name);
    git(["worktree", "add", "--detach", dir, ref], root);
    worktrees.push(dir);
    return dir;
  };

  try {
    const tags = releaseTags(git(["tag", "--list", "v*"], root).split("\n").filter(Boolean));
    const apiVersionsPath = "src/Marshal.Api/Versioning/ApiVersions.cs";
    const declared = (tag) => {
      const text = readOptional(git, tag, apiVersionsPath, root);
      return text ? apiVersionsIn(text) : { supported: [], deprecated: [] };
    };
    const newestAt = (ref) => {
      const fromClay = readOptional(git, ref, "clay.yaml", root);
      const label = fromClay ? readDocsVersion(fromClay) : null;
      if (label) return label;
      const all = declared(ref).supported;
      if (all.length === 0) throw new Error(`Cannot tell the API version at ${ref}: no 'version' in clay.yaml and no supported versions in ApiVersions.cs.`);
      return all.sort(compareApiVersions).at(-1);
    };
    const plan = planVersions({
      tags,
      newestAt,
      declaredAt: (tag) => {
        const d = declared(tag);
        return d.supported.length || d.deprecated.length ? d : { supported: [newestAt(tag)], deprecated: [] };
      },
    });

    // 1. The released part: the latest release tag, or master without any.
    const releaseRef = plan.release ?? nextRef;
    log(plan.release ? `Released docs from tag ${plan.release}.` : "No release tag yet: the released docs come from the current commit.");
    const releaseTree = addWorktree(releaseRef, "release");

    // 2. Older API versions, frozen from their tags with `clay version`.
    for (const { version, tag } of plan.older) {
      const cached = cacheDir ? join(cacheDir, tag, version) : null;
      const target = join(releaseTree, "docs", version);
      if (cached && existsSync(cached)) {
        log(`Version ${version} from the cache (${tag}).`);
        cpSync(cached, target, { recursive: true });
        continue;
      }
      log(`Freezing API ${version} from ${tag}.`);
      const tree = addWorktree(tag, `frozen-${version}`);
      clay(["version", version, "--yes"], { cwd: tree, env: {} });
      const frozen = join(tree, "docs", version);
      if (!existsSync(frozen)) throw new Error(`clay version ${version} did not produce docs/${version} at ${tag}.`);
      cpSync(frozen, target, { recursive: true });
      if (cached) cpSync(frozen, cached, { recursive: true });
    }

    // 3. Build the released part.
    const site = join(resolve(out), "public");
    rmSync(resolve(out), { recursive: true, force: true });
    clay(["build", ...(strict ? ["--strict"] : []), "--out", resolve(out)], { cwd: releaseTree, env: {} });

    // 4. The /next/ part: current commit, base URL under /next/, banner script.
    const releasedBase = baseUrlOf(readFileSync(join(releaseTree, "clay.yaml"), "utf8"));
    const nextBase = `${releasedBase}next/`;
    const nextTree = addWorktree(nextRef, "next");
    prepareNext(nextTree, releasedBase, nextBase);
    const nextOut = join(work, "next-out");
    clay(["build", ...(strict ? ["--strict"] : []), "--out", nextOut], { cwd: nextTree, env: { CLAY_BASE_URL: nextBase } });
    mkdirSync(join(site, "next"), { recursive: true });
    cpSync(join(nextOut, "public"), join(site, "next"), { recursive: true });

    log(`Site written to ${site} (released ${plan.release ?? nextRef}, older ${plan.older.map((o) => o.version).join(", ") || "none"}, next ${nextRef}).`);
    return { site, plan, releasedBase, nextBase };
  } finally {
    for (const dir of worktrees.reverse()) {
      try {
        git(["worktree", "remove", "--force", dir], root);
      } catch {
        // already gone
      }
    }
    try {
      git(["worktree", "prune"], root);
    } catch {
      // not a repository any more
    }
    rmSync(work, { recursive: true, force: true });
  }
}

/** `baseURL` of a clay.yaml text, always with a leading and trailing slash. */
export function baseUrlOf(text) {
  const m = /^baseURL:\s*(?:"([^"]*)"|'([^']*)'|([^\s#]+))/m.exec(text);
  const value = m ? (m[1] ?? m[2] ?? m[3]) : "/";
  return `/${value.replace(/^\/+|\/+$/g, "")}/`.replace(/^\/\/$/, "/");
}

function prepareNext(tree, releasedBase, nextBase) {
  const claySettings = readFileSync(join(tree, "clay.yaml"), "utf8");
  const headFile = join(tree, "head.yaml");
  if (/^head:\s*head\.yaml\s*$/m.test(claySettings) && existsSync(headFile)) {
    writeFileSync(headFile, nextHeadYaml(readFileSync(headFile, "utf8"), releasedBase, nextBase));
  } else if (!/^head:/m.test(claySettings)) {
    writeFileSync(join(tree, "clay.yaml"), `${claySettings.trimEnd()}\nhead: head.yaml\n`);
    writeFileSync(headFile, nextHeadYaml("", releasedBase, nextBase));
  } else {
    throw new Error("clay.yaml must keep its `head` tags in head.yaml (head: head.yaml) so the /next/ banner can be added.");
  }
}

const USAGE = "Usage: node scripts/build-docs-site.mjs --out <dir> [--next-ref <ref>] [--cache <dir>] [--no-strict]";

function main(argv) {
  const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");
  const options = { root, strict: true };
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === "--out" && argv[i + 1]) options.out = argv[++i];
    else if (argv[i] === "--next-ref" && argv[i + 1]) options.nextRef = argv[++i];
    else if (argv[i] === "--cache" && argv[i + 1]) options.cacheDir = resolve(argv[++i]);
    else if (argv[i] === "--no-strict") options.strict = false;
    else {
      console.error(USAGE);
      return 2;
    }
  }
  if (!options.out) {
    console.error(USAGE);
    return 2;
  }
  try {
    buildDocsSite(options);
    return 0;
  } catch (error) {
    console.error(`error: ${error.message}`);
    return 1;
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) process.exitCode = main(process.argv.slice(2));
