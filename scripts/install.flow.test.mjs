import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { readFileSync, writeFileSync, mkdirSync } from "node:fs";
import { join } from "node:path";
import { test } from "node:test";
import { baseArgs, scenario } from "./testlib/fakedocker.mjs";
import { root } from "./testlib/shell.mjs";

const lines = (text) => text.split("\n");
const calls = (s) => s.read("calls.log").split("\n").filter(Boolean);

test("a fresh LAN install ends healthy with real, tested links, the setup code and the token, and exits 0", () => {
  const s = scenario();
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 0, r.out + r.err);
  assert.match(r.out, /https:\/\/10\.0\.0\.35:8443\/setup#code=ABCDEFGHIJ/);
  assert.match(r.out, /https:\/\/localhost:8443\/setup#code=ABCDEFGHIJ/);
  assert.match(r.out, /Token \(shown once, copy it now\): tok-SECRET-VALUE/);
  assert.match(r.out, /Address: http:\/\/10\.0\.0\.35:8080/);
  assert.doesNotMatch(r.out, /<this host>|<LAN/);
  assert.ok(r.out.trimEnd().endsWith("└  Marshal is running."), r.out.slice(-300));
});

test("'running' is said only after Marshal is healthy", () => {
  const s = scenario();
  const r = s.run(baseArgs(s));
  const healthy = r.out.indexOf("Marshal is healthy.");
  assert.ok(healthy > 0);
  assert.equal(r.out.indexOf("running"), r.out.indexOf("Marshal is running") + "Marshal is ".length, "first mention of running is the ending");
  assert.ok(r.out.indexOf("Marshal is running") > healthy);
});

test("the wizard gets the host facts, the host user and the result file; the person's options come last", () => {
  const s = scenario();
  s.state("runtimes", "runc nvidia \n");
  s.run(baseArgs(s));
  const args = s.read("run.args");
  for (const expected of [
    "--rm", "--user", "0", "--add-host", "host.docker.internal:host-gateway", `${s.install}:/out`, "ghcr.io/lgruenzweilhtl/marshal:0.3.0", "init",
    "--out", "/out", "--host-uid", "--host-gid", "--from-installer", "--result", "/out/.marshal-install-result", "--host-address", "10.0.0.35",
    "--host-name", "box", "--host-timezone", "Europe/Vienna", "--gpu", "yes", "--free-disk", "40", "--used-ports", "22", "--network-subnet", "172.29.77.0/24",
  ]) {
    assert.ok(lines(args).includes(expected), `${expected} in ${args}`);
  }
  const all = lines(args).filter(Boolean);
  assert.equal(all[all.length - 1], "--non-interactive");
});

test("the wizard container gets the colour settings of the terminal, so NO_COLOR is honoured there too", () => {
  const s = scenario();
  s.run(baseArgs(s));
  const args = lines(s.read("run.args"));
  for (const name of ["NO_COLOR", "COLORTERM", "TERM"]) assert.ok(args.includes(name), `-e ${name} in ${args.join(" ")}`);
  assert.equal(args[args.indexOf("NO_COLOR") - 1], "-e");
});

test("the result file does not stay in the install folder", () => {
  const s = scenario();
  s.run(baseArgs(s));
  const listing = spawnLs(s.install);
  assert.ok(!listing.includes(".marshal-install-result"), listing);
});

function spawnLs(dir) {
  return readFileSyncDir(dir).join("\n");
}
function readFileSyncDir(dir) {
  return require_readdir(dir);
}
import { readdirSync } from "node:fs";
function require_readdir(dir) {
  return readdirSync(dir);
}

test("Ollama is started first and every model is downloaded before Marshal is started", () => {
  const s = scenario();
  s.run(baseArgs(s));
  const log = calls(s);
  const ollamaUp = log.findIndex((c) => c === "compose up -d ollama");
  const pull1 = log.findIndex((c) => c === "compose exec -T ollama ollama pull smollm2:135m");
  const pull2 = log.findIndex((c) => c === "compose exec -T ollama ollama pull all-minilm");
  const up = log.findIndex((c) => c === "compose up -d --remove-orphans");
  assert.ok(ollamaUp >= 0 && ollamaUp < pull1 && pull1 < pull2 && pull2 < up, log.join("\n"));
});

test("a crashing Marshal shows the state and the log, never says running, and exits 1", () => {
  const s = scenario();
  s.state("container_state", "restarting true 3\n");
  s.remove("up_makes_healthy");
  s.state("logs.out", "marshal-1  | fail: Marshal.Startup[0] config key http.port is invalid\n");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 1, r.out);
  assert.match(r.out, /Marshal is not running/);
  assert.match(r.out, /config key http\.port is invalid/);
  assert.match(r.out, /marshal\s+restarting/);
  assert.doesNotMatch(r.out, /Marshal is running/);
  assert.doesNotMatch(r.out, /setup#code/);
});

test("a Marshal that never becomes healthy exits 1 after the timeout, without 'running'", () => {
  const s = scenario();
  s.remove("up_makes_healthy");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 1);
  assert.match(r.out, /did not become healthy within 6 seconds/);
  assert.doesNotMatch(r.out, /Marshal is running/);
});

test("a failed model download is an open problem: exit 2, the fix is named, and the other model is still downloaded", () => {
  const s = scenario();
  s.state("pull.fail.models", "smollm2:135m\n");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 2, r.out);
  assert.match(r.out, /The download of smollm2:135m failed/);
  assert.match(r.out, /The model smollm2:135m was not downloaded/);
  assert.match(r.out, /Fix: docker compose exec ollama ollama pull smollm2:135m/);
  assert.match(r.out, /running, with 1 open problem\./);
  assert.ok(calls(s).includes("compose exec -T ollama ollama pull all-minilm"));
  assert.doesNotMatch(r.out, /└  Marshal is running\./);
});

test("running again finishes the download: only the missing model is pulled, and the result is exit 0", () => {
  const s = scenario();
  s.state("pull.fail.models", "smollm2:135m\n");
  assert.equal(s.run(baseArgs(s)).code, 2);
  s.state("pull.fail.models", "");
  s.state("result", readFileSync(join(s.fake, "result"), "utf8").replace("changed=yes", "changed=no"));
  writeFileSync(join(s.fake, "calls.log"), "");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 0, r.out);
  const pulls = calls(s).filter((c) => c.includes("ollama pull"));
  assert.deepEqual(pulls, ["compose exec -T ollama ollama pull smollm2:135m"]);
  assert.match(r.out, /all-minilm is already downloaded/);
});

test("a re-run that changed nothing does not restart Marshal", () => {
  const s = scenario();
  s.run(baseArgs(s));
  s.state("result", readFileSync(join(s.fake, "result"), "utf8").replace("changed=yes", "changed=no"));
  writeFileSync(join(s.fake, "calls.log"), "");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 0, r.out);
  assert.match(r.out, /The setup changed nothing/);
  assert.ok(!calls(s).includes("compose restart marshal"));
});

test("a re-run that changed settings restarts the running Marshal, because config/ is read at its start", () => {
  const s = scenario();
  s.run(baseArgs(s));
  writeFileSync(join(s.fake, "calls.log"), "");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 0, r.out);
  assert.ok(calls(s).includes("compose restart marshal"));
});

test("a changed HTTP port: the link and the Home Assistant address use the port from the result", () => {
  const s = scenario({ result: ["changed=yes", "reach=lan", "http_port=8081", "https_port=8444", "token_url=http://10.0.0.35:8081", "link=https://10.0.0.35:8444/", "link=https://localhost:8444/", ""].join("\n") });
  s.state("curl.rules", "8444 ok\n");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 0, r.out);
  assert.match(r.out, /https:\/\/10\.0\.0\.35:8444\/setup#code=/);
  assert.match(r.out, /Address: http:\/\/10\.0\.0\.35:8081/);
  assert.doesNotMatch(r.out, /:8443|:8080/);
});

test("exit 3 of the wizard continues, lists the problem and ends with exit 2", () => {
  const s = scenario();
  s.state("wizard.exit", "3");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 2, r.out);
  assert.match(r.out, /Part of your answers was not applied/);
});

test("a cancelled wizard exits 130 and starts nothing", () => {
  const s = scenario();
  s.state("wizard.exit", "130");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 130);
  assert.match(r.out, /Cancelled; nothing was written/);
  assert.ok(!calls(s).some((c) => c.startsWith("compose up")));
});

test("a failed wizard (also a version mismatch) exits 1 and starts nothing", () => {
  const s = scenario();
  s.state("wizard.exit", "1");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 1);
  assert.match(r.out, /The setup did not finish/);
  assert.ok(!calls(s).some((c) => c.startsWith("compose up")));
});

test("a failing check is an open problem with its fix: exit 2", () => {
  const s = scenario();
  s.state("check.out", "[ok]   embedding: ok\n[FAIL] models.standard: the model qwen3:30b is not on the server. Fix: ollama pull qwen3:30b\n");
  s.state("check.exit", "2");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 2, r.out);
  assert.match(r.out, /Open problems/);
  assert.match(r.out, /models\.standard: the model qwen3:30b is not on the server/);
  assert.match(r.out, /Fix: ollama pull qwen3:30b/);
  assert.doesNotMatch(r.out, /Then run: docker compose exec marshal marshal check/);
  assert.match(r.out, /  Fix: ollama pull qwen3:30b/);
  assert.match(r.out, /running, with 1 open problem\./);
});

test("an existing admin account: no setup code, plain links", () => {
  const s = scenario();
  s.state("setup-code.out", "The admin account already exists, so no setup code is needed.\n");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 0, r.out);
  assert.doesNotMatch(r.out, /#code=/);
  assert.match(r.out, /The admin account exists already/);
  assert.match(r.out, /https:\/\/10\.0\.0\.35:8443\//);
});

test("an existing Home Assistant token is kept: none is created, none is shown", () => {
  const s = scenario();
  s.state("tokens.list", "tid  home-assistant  [conversation]  created 2026-12-22 12:00:00Z  active\n");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 0, r.out);
  assert.ok(!calls(s).some((c) => c.includes("tokens create")));
  assert.match(r.out, /home-assistant exists already and was kept/);
  assert.doesNotMatch(r.out, /tok-SECRET-VALUE/);
});

test("a revoked token does not count: a new one is created", () => {
  const s = scenario();
  s.state("tokens.list", "tid  home-assistant  [conversation]  created 2026-12-22 12:00:00Z  revoked\n");
  const r = s.run(baseArgs(s));
  assert.match(r.out, /tok-SECRET-VALUE/);
});

test("a link that does not answer is not offered, is an open problem, and gives exit 2", () => {
  const s = scenario();
  s.state("curl.rules", "10.0.0.35 down\nlocalhost ok\n");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 2, r.out);
  assert.match(r.out, /https:\/\/10\.0\.0\.35:8443\/ does not answer/);
  assert.doesNotMatch(r.out, /https:\/\/10\.0\.0\.35:8443\/setup#code/);
  assert.match(r.out, /https:\/\/localhost:8443\/setup#code=ABCDEFGHIJ/);
});

test("when no link answers from this machine, the ending still names them with the code: the name may resolve only for the browsers", () => {
  const s = scenario();
  s.state("curl.rules", "10.0.0.35 down\nlocalhost down\n");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 2, r.out);
  assert.match(r.out, /https:\/\/10\.0\.0\.35:8443\/setup#code=ABCDEFGHIJ/);
  assert.match(r.out, /none of the links answered from this machine/i);
});

test("Marshal's own certificate is private on purpose: a link that answers only without the certificate check is fine on the LAN", () => {
  const s = scenario();
  s.state("curl.rules", "10.0.0.35 insecure\nlocalhost insecure\n");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 0, r.out);
  assert.match(r.out, /Your browser warns about the certificate/);
});

test("a domain whose certificate is not trusted is an open problem", () => {
  const s = scenario({ result: ["changed=yes", "reach=domain", "http_port=8080", "token_url=http://10.0.0.35:8080", "link=https://marshal.example.com/", ""].join("\n") });
  s.state("curl.rules", "marshal.example.com insecure\n");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 2, r.out);
  assert.match(r.out, /certificate is not trusted/);
  assert.doesNotMatch(r.out, /Your browser warns about the certificate/);
});

test("--no-start installs without starting and says it is not running; the model commands are printed", () => {
  const s = scenario();
  const r = s.run(baseArgs(s, ["--no-start"]));
  assert.equal(r.code, 0, r.out);
  assert.match(r.out, /Marshal is installed but not running/);
  assert.match(r.out, /docker compose exec ollama ollama pull smollm2:135m/);
  assert.ok(!calls(s).some((c) => c.startsWith("compose up")));
  assert.doesNotMatch(r.out, /Marshal is running/);
});

test("with a terminal the start question is asked, and 'n' does not start", () => {
  const s = scenario();
  const tty = join(s.dir, "tty");
  writeFileSync(tty, "n\n");
  const r = s.run(["--dir", s.install, "--version", "0.3.0"], { env: { MARSHAL_TTY: tty } });
  assert.equal(r.code, 0, r.out);
  assert.match(r.out, /Start Marshal now\?/);
  assert.ok(!calls(s).some((c) => c.startsWith("compose up")));
});

test("with a terminal, the default of the start question is yes", () => {
  const s = scenario();
  const tty = join(s.dir, "tty");
  writeFileSync(tty, "\n");
  const r = s.run(["--dir", s.install, "--version", "0.3.0"], { env: { MARSHAL_TTY: tty } });
  assert.equal(r.code, 0, r.out);
  assert.ok(calls(s).includes("compose up -d --remove-orphans"));
});

test("without a terminal and without --non-interactive the installer stops before anything is written", () => {
  const s = scenario();
  const r = s.run(["--dir", s.install, "--version", "0.3.0"]);
  assert.equal(r.code, 1);
  assert.match(r.out, /No terminal for the wizard/);
  assert.ok(!calls(s).some((c) => c.startsWith("run ")));
});

test("run from a pipe (curl | sh): stdin is the script, and nothing eats it", () => {
  const s = scenario();
  const script = readFileSync(join(root, "install.sh"), "utf8");
  const r = s.run(["-s", "--", ...baseArgs(s)].slice(0, 0), {});
  assert.ok(r.out.length >= 0);
  const piped = spawnPiped(s, script, baseArgs(s));
  assert.equal(piped.code, 0, piped.out);
  assert.match(piped.out, /Marshal is running\./);
});

import { spawnSync } from "node:child_process";
function spawnPiped(s, script, args) {
  const r = spawnSync("sh", ["-s", "--", ...args], {
    env: { PATH: s.box.path, HOME: s.dir, MARSHAL_HEALTH_TIMEOUT: "6", MARSHAL_TTY: join(s.dir, "no-tty") },
    input: script,
    encoding: "utf8",
    timeout: 60000,
  });
  return { out: r.stdout + r.stderr, code: r.status };
}

test("--secrets mounts the folder read-only and passes only paths; the values never appear", () => {
  const s = scenario();
  const secrets = join(s.dir, "my-secrets");
  mkdirSync(secrets);
  writeFileSync(join(secrets, "ha_token"), "SUPER-SECRET-HA\n");
  const r = s.run(baseArgs(s, ["--secrets", secrets]));
  assert.equal(r.code, 0, r.out);
  const args = lines(s.read("run.args"));
  assert.ok(args.includes(`${secrets}:/secrets-in:ro`));
  assert.ok(args.includes("--secret"));
  assert.ok(args.includes("ha_token=@/secrets-in/ha_token"));
  assert.ok(!r.out.includes("SUPER-SECRET-HA") && !s.read("calls.log").includes("SUPER-SECRET-HA"));
});

test("--secrets without --non-interactive is refused before anything runs", () => {
  const s = scenario();
  const secrets = join(s.dir, "my-secrets");
  mkdirSync(secrets);
  const r = s.run(["--dir", s.install, "--version", "0.3.0", "--secrets", secrets]);
  assert.equal(r.code, 1);
  assert.match(r.out, /--secrets needs -- --non-interactive/);
  assert.ok(!calls(s).some((c) => c.startsWith("run ")));
});

test("the update command and the backup place are in the ending", () => {
  const s = scenario();
  const r = s.run(baseArgs(s));
  assert.match(r.out, /Update later: cd .*install && \.\/update\.sh/);
  assert.match(r.out, /\/data\/backups/);
});

test("Ctrl+C while Marshal is starting leaves no half-true message and exits 130", async () => {
  const s = scenario({ extra: { sleeper: "exec /bin/sleep 30" } });
  // `docker compose up -d` hangs: the installer is in the start phase.
  const hang = readFileSync(join(s.box.bin, "docker"), "utf8").replace("      up)\n", "      up)\n        [ -z \"$HANG\" ] || exec /bin/sleep 30\n");
  writeFileSync(join(s.box.bin, "docker"), hang);
  const child = spawn("sh", [join(root, "install.sh"), ...baseArgs(s)], {
    env: { PATH: s.box.path, HOME: s.dir, HANG: "1", MARSHAL_HEALTH_TIMEOUT: "6", MARSHAL_TTY: join(s.dir, "no-tty") },
    detached: true,
  });
  let out = "";
  child.stdout.on("data", (d) => (out += d));
  await new Promise((resolve) => {
    const timer = setInterval(() => {
      if (out.includes("Start") && calls(s).some((c) => c.startsWith("compose up"))) {
        clearInterval(timer);
        resolve();
      }
    }, 100);
  });
  process.kill(-child.pid, "SIGINT");
  const code = await new Promise((resolve) => child.on("close", resolve));
  assert.equal(code, 130, out);
  assert.match(out, /Interrupted/);
  assert.match(out, /may be only partly started/);
  assert.doesNotMatch(out, /Marshal is running/);
});

test("Ctrl+C during an image download says that nothing was started", async () => {
  const s = scenario();
  s.state("images_needed", "ollama/ollama:latest\n");
  const docker = readFileSync(join(s.box.bin, "docker"), "utf8").replace("  pull) ", "  pull) exec /bin/sleep 30; ");
  writeFileSync(join(s.box.bin, "docker"), docker);
  const child = spawn("sh", [join(root, "install.sh"), ...baseArgs(s)], {
    env: { PATH: s.box.path, HOME: s.dir, MARSHAL_TTY: join(s.dir, "no-tty") },
    detached: true,
  });
  let out = "";
  child.stdout.on("data", (d) => (out += d));
  await new Promise((resolve) => {
    const timer = setInterval(() => {
      if (calls(s).some((c) => c.startsWith("pull "))) {
        clearInterval(timer);
        resolve();
      }
    }, 100);
  });
  process.kill(-child.pid, "SIGINT");
  const code = await new Promise((resolve) => child.on("close", resolve));
  assert.equal(code, 130, out);
  assert.match(out, /nothing was started/i);
  assert.doesNotMatch(out, /partly started/);
});

test("Ctrl+C before anything is changed says so", async () => {
  const s = scenario();
  // The wizard hangs: the person cancels it.
  const docker = readFileSync(join(s.box.bin, "docker"), "utf8").replace("  run)\n", "  run)\n    exec /bin/sleep 30\n");
  writeFileSync(join(s.box.bin, "docker"), docker);
  const child = spawn("sh", [join(root, "install.sh"), ...baseArgs(s)], {
    env: { PATH: s.box.path, HOME: s.dir, MARSHAL_TTY: join(s.dir, "no-tty") },
    detached: true,
  });
  let out = "";
  child.stdout.on("data", (d) => (out += d));
  await new Promise((resolve) => {
    const timer = setInterval(() => {
      if (calls(s).some((c) => c.startsWith("run "))) {
        clearInterval(timer);
        resolve();
      }
    }, 100);
  });
  process.kill(-child.pid, "SIGINT");
  const code = await new Promise((resolve) => child.on("close", resolve));
  assert.equal(code, 130, out);
  assert.match(out, /Cancelled during the setup/);
  assert.doesNotMatch(out, /Marshal is running/);
});

test("after a crash loop the next run restarts Marshal with the fixed configuration, although the setup changed nothing", () => {
  const s = scenario();
  s.state("container_state", "restarting true 3\n");
  s.remove("up_makes_healthy");
  s.state("restart_makes_healthy");
  s.state("result", readFileSync(join(s.fake, "result"), "utf8").replace("changed=yes", "changed=no"));
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 0, r.out);
  assert.ok(calls(s).includes("compose restart marshal"));
});

test("settings of a run that ended before the restart are applied by the next one", () => {
  const s = scenario();
  s.run(baseArgs(s));
  assert.equal(s.run(["--dir", s.install, "--version", "0.3.0", "--no-start", "--", "--non-interactive"]).code, 0);
  s.state("result", readFileSync(join(s.fake, "result"), "utf8").replace("changed=yes", "changed=no"));
  writeFileSync(join(s.fake, "calls.log"), "");
  assert.equal(s.run(baseArgs(s)).code, 0);
  assert.ok(calls(s).includes("compose restart marshal"));
  writeFileSync(join(s.fake, "calls.log"), "");
  assert.equal(s.run(baseArgs(s)).code, 0);
  assert.ok(!calls(s).includes("compose restart marshal"), "applied once");
});

test("a changed domain restarts the running Caddy too, because it reads the Caddyfile at its start", () => {
  const s = scenario();
  s.run(baseArgs(s));
  s.state("caddy_running");
  writeFileSync(join(s.fake, "calls.log"), "");
  assert.equal(s.run(baseArgs(s)).code, 0);
  assert.ok(calls(s).includes("compose restart caddy"));
});

test("a service that left compose.yaml is stopped: Caddy must not keep ports 80 and 443", () => {
  const s = scenario();
  s.run(baseArgs(s));
  assert.ok(calls(s).includes("compose up -d --remove-orphans"));
});

test("another Compose project of the same name is not touched: the installer stops before it starts anything", () => {
  const s = scenario();
  s.state("project_dirs", "/srv/other/marshal\n");
  const r = s.run(baseArgs(s));
  assert.equal(r.code, 1, r.out);
  assert.match(r.out, /\/srv\/other\/marshal/);
  assert.ok(!calls(s).some((c) => c.startsWith("compose up")));
});
