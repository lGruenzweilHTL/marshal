import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { test } from "node:test";
import { root, runFunctions, sandbox } from "./testlib/shell.mjs";

const begin = "# --- health:begin";
const end = "# --- health:end";

function healthBlock(file) {
  const text = readFileSync(resolve(root, file), "utf8");
  const from = text.indexOf(begin);
  const to = text.indexOf(end);
  assert.ok(from >= 0 && to > from, `${file} has the health block markers`);
  return text.slice(from, to + end.length);
}

test("install.sh and update.sh carry an exact copy of scripts/health.sh", () => {
  const source = healthBlock("scripts/health.sh");
  assert.equal(healthBlock("install.sh"), source);
  assert.equal(healthBlock("update.sh"), source);
});

// docker answers like a Marshal container: `health` is the reply of /health, `state` the container state.
function waiting({ health, state }, timeout = 9) {
  const box = sandbox();
  box.stub("sleep", "exit 0");
  box.stub(
    "docker",
    `case "$*" in
  "compose exec"*) ${health ? 'printf "HTTP/1.0 200 OK\\n"' : "exit 1"} ;;
  "compose ps -a -q marshal") echo cid ;;
  "inspect"*) echo "${state}" ;;
esac`,
  );
  return runFunctions(box, `health_timeout=${timeout}; s=0; wait_healthy || s=$?; echo "status=$s"`, {}, "install.sh").out.trim();
}

test("wait_healthy returns 0 as soon as /health answers 200", () => {
  assert.equal(waiting({ health: true, state: "running false 0" }), "status=0");
});

test("wait_healthy gives up with 1 after the timeout while the container is up but not healthy", () => {
  assert.equal(waiting({ health: false, state: "running false 0" }), "status=1");
});

test("wait_healthy returns 2 at once for a stopped container, one that is restarting, or one that has restarted twice", () => {
  assert.equal(waiting({ health: false, state: "exited false 0" }), "status=2");
  assert.equal(waiting({ health: false, state: "restarting true 1" }), "status=2");
  assert.equal(waiting({ health: false, state: "running false 2" }), "status=2");
});

test("a container that restarted once and is starting again is still waited for", () => {
  assert.equal(waiting({ health: false, state: "running false 1" }), "status=1");
});

test("wait_healthy works the same from update.sh", () => {
  const box = sandbox();
  box.stub("sleep", "exit 0");
  box.stub("docker", 'case "$*" in "compose exec"*) exit 1 ;; "compose ps -a -q marshal") echo cid ;; inspect*) echo "dead false 0" ;; esac');
  const out = runFunctions(box, "health_timeout=9; s=0; wait_healthy || s=$?; echo status=$s", { MARSHAL_UPDATE_LIB: "1" }, "scripts/health.sh").out.trim();
  assert.equal(out, "status=2");
});
