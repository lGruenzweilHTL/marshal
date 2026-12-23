import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { test } from "node:test";
import { root } from "./testlib/shell.mjs";
import { proxyResult, scenario } from "./testlib/fakeupdate.mjs";

const calls = (s) => s.read("calls.log").split("\n").filter(Boolean);
const lines = (text) => text.split("\n");

test("the layout of the new release is made after the backup and the image line, before the restart, with the host facts", () => {
  const s = scenario();
  const r = s.run();
  assert.equal(r.code, 0, r.out + r.err);
  const log = calls(s);
  const index = (needle) => log.findIndex((line) => line.includes(needle));
  assert.ok(index("marshal backup") < index("migrate-config"), log.join("\n"));
  assert.ok(index("migrate-config") < index(" init "), log.join("\n"));
  assert.ok(index(" init ") < index("compose up -d"), log.join("\n"));
  // The image line already names the new version when init runs, so a normal re-run does not refuse it.
  assert.match(s.read("image.at.init"), /marshal:0\.3\.0/);
  const args = lines(s.read("init.args"));
  for (const expected of ["--rm", "--user", "0", "init", "--upgrade", "--out", "/out", "--host-uid", "--host-gid", "--result", "/out/.marshal-upgrade-result", "--host-address", "10.0.0.35", "--host-name", "box", "--used-ports", "22,8080"]) {
    assert.ok(args.includes(expected), `${expected} in ${args.join(" ")}`);
  }
  assert.ok(args.includes(`${s.install}:/out`));
  assert.ok(!args.includes("--non-interactive") && !args.includes("--from-installer"));
});

test("a LAN install ends healthy with the tested HTTPS link, the HTTP address, and the check, without a code when the account exists", () => {
  const s = scenario();
  const r = s.run();
  assert.equal(r.code, 0, r.out + r.err);
  assert.match(r.out, /https:\/\/10\.0\.0\.35:8443\/ answers \(with Marshal's own certificate\)/);
  assert.match(r.out, /\n│ {2}The admin account exists already\. Open:\n│ {2} {2}https:\/\/10\.0\.0\.35:8443\/\n/);
  assert.match(r.out, /http:\/\/10\.0\.0\.35:8080/);
  assert.doesNotMatch(r.out, /Setup code/);
  assert.match(r.out, /marshal check/);
  assert.ok(r.out.trimEnd().endsWith("└  Marshal is now at 0.3.0."), r.out.slice(-300));
  assert.ok(r.out.indexOf("Marshal is now at") > r.out.indexOf("answers"), "the end comes after the link test");
  assert.match(s.file("compose.yaml"), /8443:8443/);
  assert.equal(s.exists(".marshal-upgrade-result"), false);
});

test("an install whose admin account was never created gets the setup code and a link with it", () => {
  const s = scenario();
  s.state("setup-code.out", "Setup code for the admin account (it works once; a new call replaces it):\nABCDEFGHIJ\nOpen /setup in the browser and enter it there.\n");
  const r = s.run();
  assert.equal(r.code, 0, r.out + r.err);
  assert.match(r.out, /https:\/\/10\.0\.0\.35:8443\/setup#code=ABCDEFGHIJ/);
  assert.match(r.out, /Setup code: ABCDEFGHIJ/);
});

test("a proxy install tests its public link and gets no HTTPS port of its own", () => {
  const s = scenario({ result: proxyResult, config: "marshal-0.2.0-proxy.yaml" });
  const r = s.run();
  assert.equal(r.code, 0, r.out + r.err);
  assert.match(r.out, /https:\/\/marshal\.example\.com\/ answers/);
  assert.doesNotMatch(r.out, /8443/);
  assert.doesNotMatch(r.out, /certificate warns|browser warns/i);
});

test("a failed check is a warning with its fix: the update stays", () => {
  const s = scenario();
  s.state("check.out", "[FAIL] models.fast: connection refused. Fix: start the model server.\n[ok]   embedding: ok\n");
  s.state("check.exit", "2");
  const r = s.run();
  assert.equal(r.code, 0, r.out + r.err);
  assert.match(r.out, /models\.fast: connection refused/);
  assert.match(r.out, /Fix: start the model server\./);
  assert.match(r.out, /Marshal is now at 0\.3\.0, with 1 open problem\./);
  assert.doesNotMatch(r.out, /rolled back|restored/i);
  assert.match(s.file("compose.yaml"), /marshal:0\.3\.0/);
});

test("an edited compose.yaml: the update goes on with the new image, the proposal is named, and no HTTPS link is promised", () => {
  const s = scenario();
  s.state("upgrade.exit", "3");
  s.state("upgrade.result", ["changed=yes", "layout=edited", "https=edited", "reach=lan", "http_port=8080", "token_url=http://10.0.0.35:8080", "config_editor=no", ""].join("\n"));
  s.state("upgrade.compose", s.file("compose.yaml").replace("marshal:0.2.0", "marshal:0.3.0"));
  s.state("upgrade.new", "# the new layout\n");
  const r = s.run();
  assert.equal(r.code, 0, r.out + r.err);
  assert.match(r.out, /compose\.yaml\.new/);
  assert.match(r.out, /edited/);
  assert.doesNotMatch(r.out, /8443/);
  assert.match(r.out, /Marshal is now at 0\.3\.0, with 1 open problem\./);
  assert.match(s.file("compose.yaml"), /marshal:0\.3\.0/);
  assert.equal(s.file("compose.yaml.new"), "# the new layout\n");
});

test("port 8443 taken: the update goes on and says what is missing and how to finish", () => {
  const s = scenario();
  s.state("upgrade.exit", "3");
  s.state("upgrade.result", ["changed=yes", "layout=upgraded", "https=port", "reach=lan", "http_port=8080", "token_url=http://10.0.0.35:8080", "config_editor=no", ""].join("\n"));
  s.state("ss.extra", "LISTEN 0 4096 0.0.0.0:8443 0.0.0.0:*\n");
  const r = s.run();
  assert.equal(r.code, 0, r.out + r.err);
  assert.match(lines(s.read("init.args")).join(" "), /--used-ports 22,8080,8443/);
  assert.match(r.out, /8443 is in use/);
  assert.match(r.out, /install\.sh/);
  assert.match(r.out, /with 1 open problem/);
});

// ---- Failure: everything is put back

test("a failing upgrade step restores compose.yaml and config/ completely and starts 0.2.0 again", () => {
  const s = scenario();
  const before = s.snapshot();
  s.state("upgrade.fail");
  const r = s.run();
  assert.equal(r.code, 1, r.out + r.err);
  assert.deepEqual(s.snapshot(), before);
  assert.match(r.out, /0\.2\.0 is running again/);
  assert.match(r.out, /The update to 0\.3\.0 failed; 0\.2\.0 is restored\./);
  assert.doesNotMatch(r.out, /Marshal is now at/);
});

test("a failure after the upgrade step (docker compose up fails): complete rollback, the new files go, the user's own stay", () => {
  const s = scenario();
  mkdirSync(join(s.install, "caddy"));
  writeFileSync(join(s.install, "caddy", "Caddyfile"), "my own caddyfile\n");
  writeFileSync(join(s.install, "notes.txt"), "my notes\n");
  const before = s.snapshot();
  s.state("upgrade.new", "# the new layout\n");
  s.state("upgrade.caddyfile", "overwritten by the upgrade\n");
  s.state("up.fail.once");
  const r = s.run();
  assert.equal(r.code, 1, r.out + r.err);
  assert.deepEqual(s.snapshot(), before);
  assert.equal(s.exists("compose.yaml.new"), false);
  assert.equal(s.file("notes.txt"), "my notes\n");
  assert.equal(s.file("caddy/Caddyfile"), "my own caddyfile\n");
  assert.match(r.out, /0\.2\.0 is running again/);
});

test("a compose.yaml.new that was there before is put back, not deleted", () => {
  const s = scenario();
  writeFileSync(join(s.install, "compose.yaml.new"), "an older proposal of mine\n");
  const before = s.snapshot();
  s.state("upgrade.new", "# the new layout\n");
  s.state("up.fail.once");
  const r = s.run();
  assert.equal(r.code, 1, r.out + r.err);
  assert.deepEqual(s.snapshot(), before);
});

test("Marshal that never becomes healthy after the upgrade: complete rollback, 0.2.0 healthy again", () => {
  const s = scenario();
  const before = s.snapshot();
  s.state("unhealthy.new");
  s.state("upgrade.new", "# the new layout\n");
  const r = s.run();
  assert.equal(r.code, 1, r.out + r.err);
  assert.deepEqual(s.snapshot(), before);
  assert.match(r.out, /did not become healthy in time/);
  assert.match(r.out, /0\.2\.0 is running again/);
  assert.doesNotMatch(r.out, /Marshal is now at/);
});

test("a rollback names the database only when the new version ran: a failed docker compose up is not that", () => {
  const s = scenario();
  // The old container logged its own migrations when it started long ago; that is not a reason to warn.
  s.state("logs.out", "old line\nApplied 41 pending database migrations\n");
  s.state("up.fail.once");
  const r = s.run();
  assert.equal(r.code, 1);
  assert.doesNotMatch(r.out, /may already have changed the database/);
  assert.match(s.read("calls.log"), /compose logs --no-color --since \S+ marshal/);
});

test("a rollback after the new version ran and migrated the database says how to restore it", () => {
  const s = scenario();
  s.state("unhealthy.new");
  s.state("logs.since", "Applied 3 pending database migrations\n");
  const r = s.run();
  assert.equal(r.code, 1);
  assert.match(r.out, /may already have changed the database/);
  assert.match(r.out, /cp \/data\/backups\/20261222-010203\/marshal\.db/);
});

test("a failed config migration still rolls back as before", () => {
  const s = scenario();
  const before = s.snapshot();
  s.state("migrate.fail");
  const r = s.run();
  assert.equal(r.code, 1);
  assert.deepEqual(s.snapshot(), before);
});

test("--rollback after a finished update puts the files back and removes only the files the update created", () => {
  const s = scenario();
  writeFileSync(join(s.install, "notes.txt"), "my notes\n");
  const before = s.snapshot();
  s.state("upgrade.new", "# the new layout\n");
  assert.equal(s.run().code, 0);
  assert.equal(s.exists("compose.yaml.new"), true);
  const r = s.run(["--rollback", "--yes"]);
  assert.equal(r.code, 0, r.out + r.err);
  assert.deepEqual(s.snapshot(), before);
});

test("--rollback skips the copies the installer made of the updated install, and takes the one from before the update", () => {
  const s = scenario();
  const before = s.snapshot();
  assert.equal(s.run().code, 0);
  mkdirSync(join(s.install, "backups/29991231-235959"), { recursive: true });
  writeFileSync(join(s.install, "backups/29991231-235959/compose.yaml"), readFileSync(join(s.install, "compose.yaml")));
  mkdirSync(join(s.install, "backups/29991231-235959-2"), { recursive: true });
  const r = s.run(["--rollback", "--yes"]);
  assert.equal(r.code, 0, r.out + r.err);
  rmSync(join(s.install, "backups/29991231-235959"), { recursive: true });
  rmSync(join(s.install, "backups/29991231-235959-2"), { recursive: true });
  assert.deepEqual(s.snapshot(), before);
});

// ---- The hand-over from the update.sh of 0.2.0

test("the update.sh of 0.2.0 hands over to this one with --to, --yes and --resumed, and the update goes through", { skip: !tagExists("v0.2.0") }, () => {
  const old = execFileSync("git", ["show", "v0.2.0:update.sh"], { cwd: root, encoding: "utf8" }).replace("__VERSION__", "0.2.0");
  const s = scenario();
  const script = join(s.install, "update.sh");
  writeFileSync(script, old);
  const r = s.run(["--yes"], { script });
  assert.equal(r.code, 0, r.out + r.err);
  assert.match(r.out, /Continuing with the update\.sh of 0\.3\.0\./);
  assert.match(r.out, /Marshal is now at 0\.3\.0\./);
  assert.match(s.read("init.args"), /--upgrade/);
});

function tagExists(tag) {
  try {
    execFileSync("git", ["rev-parse", "--verify", `refs/tags/${tag}`], { cwd: root, stdio: "ignore" });
    return true;
  } catch {
    return false;
  }
}
