import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { apiVersionsIn, baseUrlOf, buildDocsSite, nextHeadYaml, planVersions, releaseTags } from "./build-docs-site.mjs";

test("releaseTags keeps release tags only, newest first", () => {
  assert.deepEqual(releaseTags(["v0.2.0", "v0.10.0", "v0.1.0", "v0.3.0-rc.1", "nightly", "v1.0.0"]), ["v1.0.0", "v0.10.0", "v0.2.0", "v0.1.0"]);
});

test("apiVersionsIn reads supported and deprecated lists", () => {
  const text = `
    public static readonly ApiVersion V1 = new(1, 0);
    public static readonly ApiVersion V11 = new(1, 1);
    public static readonly ApiVersion V2 = new(2, 0);
    public static IReadOnlyList<ApiVersion> Supported { get; } = [V11, V2];
    public static IReadOnlyList<ApiVersion> Deprecated { get; } = [V1];`;
  assert.deepEqual(apiVersionsIn(text), { supported: ["1.1", "2.0"], deprecated: ["1.0"] });
  assert.deepEqual(apiVersionsIn("public static IReadOnlyList<ApiVersion> Supported { get; } = [];"), { supported: [], deprecated: [] });
  assert.throws(() => apiVersionsIn("Supported { get; } = [V9];"), /V9/);
});

test("planVersions picks the latest tag that shipped each older version as its newest", () => {
  const newest = { "v0.4.0": "1.1", "v0.3.0": "1.1", "v0.2.0": "1.0", "v0.1.0": "1.0" };
  const plan = planVersions({
    tags: ["v0.4.0", "v0.3.0", "v0.2.0", "v0.1.0"],
    newestAt: (tag) => newest[tag],
    declaredAt: () => ({ supported: ["1.1"], deprecated: ["1.0"] }),
  });
  assert.deepEqual(plan, { release: "v0.4.0", older: [{ version: "1.0", tag: "v0.2.0" }] });
});

test("planVersions: no tags means no release and no older versions; an unshipped version fails loudly", () => {
  assert.deepEqual(planVersions({ tags: [], newestAt: () => "1.0", declaredAt: () => ({ supported: ["1.0"], deprecated: [] }) }), { release: null, older: [] });
  assert.throws(
    () => planVersions({ tags: ["v0.1.0"], newestAt: () => "1.1", declaredAt: () => ({ supported: ["1.1"], deprecated: ["1.0"] }) }),
    /1\.0.*no release tag/,
  );
});

test("baseUrlOf normalizes the slashes", () => {
  assert.equal(baseUrlOf('baseURL: "/marshal/"\n'), "/marshal/");
  assert.equal(baseUrlOf("baseURL: marshal\n"), "/marshal/");
  assert.equal(baseUrlOf("title: x\n"), "/");
});

test("nextHeadYaml moves asset links under /next/ and adds the banner script once", () => {
  const head = 'link:\n  - rel: "stylesheet"\n    href: "/marshal/docs/assets/marshal.css"\n';
  const yaml = nextHeadYaml(head, "/marshal/", "/marshal/next/");
  assert.match(yaml, /href: "\/marshal\/next\/docs\/assets\/marshal\.css"/);
  assert.match(yaml, /^script:\n {2}- code: "/m);
  assert.match(yaml, /role/);
  assert.throws(() => nextHeadYaml(`${head}script:\n  - src: x\n`, "/marshal/", "/marshal/next/"), /script list/);
});

// ---- the whole flow against a temporary git repository, with Clay replaced by a fake ----

const read = (path) => readFileSync(path, "utf8");

function git(cwd, ...args) {
  return execFileSync("git", args, { cwd, encoding: "utf8", env: { ...process.env, GIT_AUTHOR_NAME: "t", GIT_AUTHOR_EMAIL: "t@t", GIT_COMMITTER_NAME: "t", GIT_COMMITTER_EMAIL: "t@t" } }).trim();
}

function apiVersions(supported, all) {
  const declarations = all.map((v) => `public static readonly ApiVersion V${v.replace(".", "")} = new(${v.replace(".", ", ")});`).join("\n");
  return `${declarations}\npublic static IReadOnlyList<ApiVersion> Supported { get; } = [${supported.map((v) => `V${v.replace(".", "")}`).join(", ")}];\npublic static IReadOnlyList<ApiVersion> Deprecated { get; } = [];\n`;
}

function commit(repo, { apiVersion, supported, text, message, tag }) {
  mkdirSync(join(repo, "src/Marshal.Api/Versioning"), { recursive: true });
  mkdirSync(join(repo, "docs/latest"), { recursive: true });
  writeFileSync(join(repo, "src/Marshal.Api/Versioning/ApiVersions.cs"), apiVersions(supported, ["1.0", "1.1"]));
  writeFileSync(join(repo, "clay.yaml"), `title: T\nbaseURL: "/site/"\nversion: "${apiVersion}"\nhead: head.yaml\n`);
  writeFileSync(join(repo, "head.yaml"), 'link:\n  - rel: "stylesheet"\n    href: "/site/docs/assets/marshal.css"\n');
  writeFileSync(join(repo, "docs/latest/index.md"), text);
  git(repo, "add", "-A");
  git(repo, "commit", "-q", "-m", message);
  if (tag) git(repo, "tag", tag);
}

/** What the real clay does that matters here: `version` copies docs/latest, `build` writes one page per version. */
function fakeClay() {
  const calls = [];
  return {
    calls,
    clay(args, { cwd, env }) {
      calls.push({ args, cwd, env });
      if (args[0] === "version") {
        cpSync(join(cwd, "docs/latest"), join(cwd, "docs", args[1]), { recursive: true });
        return;
      }
      const out = join(args[args.indexOf("--out") + 1], "public");
      mkdirSync(out, { recursive: true });
      writeFileSync(join(out, "index.html"), read(join(cwd, "docs/latest/index.md")));
      writeFileSync(join(out, "head.txt"), read(join(cwd, "head.yaml")));
      writeFileSync(join(out, "base.txt"), env.CLAY_BASE_URL ?? "(clay.yaml)");
      for (const entry of readdirSync(join(cwd, "docs"), { withFileTypes: true })) {
        if (!entry.isDirectory() || entry.name === "latest") continue;
        mkdirSync(join(out, entry.name), { recursive: true });
        writeFileSync(join(out, entry.name, "index.html"), read(join(cwd, "docs", entry.name, "index.md")));
      }
    },
  };
}

function makeRepo() {
  const repo = mkdtempSync(join(tmpdir(), "docs-site-repo-"));
  git(repo, "init", "-q", "-b", "master");
  commit(repo, { apiVersion: "1.0", supported: ["1.0"], text: "docs of 0.1.0", message: "release 0.1.0", tag: "v0.1.0" });
  commit(repo, { apiVersion: "1.1", supported: ["1.0", "1.1"], text: "docs of 0.2.0", message: "release 0.2.0", tag: "v0.2.0" });
  commit(repo, { apiVersion: "1.1", supported: ["1.0", "1.1"], text: "docs on master", message: "docs change" });
  return repo;
}

test("builds released docs at /, the frozen API 1.0 at /1.0/ and master at /next/, leaving the working tree clean", () => {
  const repo = makeRepo();
  const out = mkdtempSync(join(tmpdir(), "docs-site-out-"));
  const fake = fakeClay();
  try {
    const logs = [];
    buildDocsSite({ root: repo, out, tools: { git: (args, cwd) => git(cwd, ...args), clay: fake.clay }, log: (m) => logs.push(m) });
    const site = join(out, "public");
    assert.equal(read(join(site, "index.html")), "docs of 0.2.0");
    assert.equal(read(join(site, "1.0/index.html")), "docs of 0.1.0");
    assert.equal(read(join(site, "next/index.html")), "docs on master");
    assert.equal(read(join(site, "base.txt")), "(clay.yaml)");
    assert.equal(read(join(site, "next/base.txt")), "/site/next/");
    // the released site has no banner and its own asset link
    assert.doesNotMatch(read(join(site, "head.txt")), /script:/);
    assert.match(read(join(site, "head.txt")), /"\/site\/docs\/assets\/marshal\.css"/);
    // the /next/ build has the banner and the asset link under /next/
    assert.match(read(join(site, "next/head.txt")), /^script:/m);
    assert.match(read(join(site, "next/head.txt")), /"\/site\/next\/docs\/assets\/marshal\.css"/);
    assert.ok(fake.calls.filter((c) => c.args[0] === "build").every((c) => c.args.includes("--strict")));
    // nothing frozen or temporary stays behind
    assert.equal(git(repo, "status", "--porcelain"), "");
    assert.equal(existsSync(join(repo, "docs/1.0")), false);
    assert.equal(git(repo, "worktree", "list").split("\n").length, 1);
  } finally {
    rmSync(repo, { recursive: true, force: true });
    rmSync(out, { recursive: true, force: true });
  }
});

test("a cache directory keeps a frozen version for the next run", () => {
  const repo = makeRepo();
  const out = mkdtempSync(join(tmpdir(), "docs-site-out-"));
  const cacheDir = mkdtempSync(join(tmpdir(), "docs-site-cache-"));
  try {
    for (const run of [1, 2]) {
      const fake = fakeClay();
      buildDocsSite({ root: repo, out, cacheDir, tools: { git: (args, cwd) => git(cwd, ...args), clay: fake.clay }, log: () => {} });
      assert.equal(fake.calls.filter((c) => c.args[0] === "version").length, run === 1 ? 1 : 0);
      assert.equal(read(join(out, "public/1.0/index.html")), "docs of 0.1.0");
    }
  } finally {
    for (const dir of [repo, out, cacheDir]) rmSync(dir, { recursive: true, force: true });
  }
});

test("without a release tag the released docs come from the current commit and there are no older versions", () => {
  const repo = mkdtempSync(join(tmpdir(), "docs-site-repo-"));
  const out = mkdtempSync(join(tmpdir(), "docs-site-out-"));
  try {
    git(repo, "init", "-q", "-b", "master");
    commit(repo, { apiVersion: "1.0", supported: ["1.0"], text: "docs on master", message: "first" });
    buildDocsSite({ root: repo, out, tools: { git: (args, cwd) => git(cwd, ...args), clay: fakeClay().clay }, log: () => {} });
    assert.equal(read(join(out, "public/index.html")), "docs on master");
    assert.equal(read(join(out, "public/next/index.html")), "docs on master");
    assert.equal(existsSync(join(out, "public/1.0")), false);
  } finally {
    for (const dir of [repo, out]) rmSync(dir, { recursive: true, force: true });
  }
});

test("a failing build fails the run and still removes its worktrees", () => {
  const repo = makeRepo();
  const out = mkdtempSync(join(tmpdir(), "docs-site-out-"));
  try {
    const fake = fakeClay();
    const clay = (args, context) => {
      if (args[0] === "build") throw new Error("broken link");
      fake.clay(args, context);
    };
    assert.throws(() => buildDocsSite({ root: repo, out, tools: { git: (args, cwd) => git(cwd, ...args), clay }, log: () => {} }), /broken link/);
    assert.equal(git(repo, "worktree", "list").split("\n").length, 1);
  } finally {
    for (const dir of [repo, out]) rmSync(dir, { recursive: true, force: true });
  }
});
