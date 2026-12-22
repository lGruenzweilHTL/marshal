import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");
const begin = "# --- style:begin";
const end = "# --- style:end";

// The text between the marker lines, markers included.
function styleBlock(file) {
  const text = readFileSync(resolve(root, file), "utf8");
  const from = text.indexOf(begin);
  const to = text.indexOf(end);
  assert.ok(from >= 0 && to > from, `${file} has the style block markers`);
  return text.slice(from, to + end.length);
}

test("install.sh and update.sh carry an exact copy of scripts/style.sh", () => {
  const source = styleBlock("scripts/style.sh");
  assert.equal(styleBlock("install.sh"), source);
  assert.equal(styleBlock("update.sh"), source);
});

// Runs the style functions in sh and returns what they print.
function render(env) {
  const script = `. "${root}/scripts/style.sh"; ui_title T; ui_gap; ui_open Q; ui_gutter g; ui_muted m; ui_answered A B; ui_warn W; ui_error E; ui_info I; ui_summary S`;
  return execFileSync("sh", ["-c", script], { env: { PATH: process.env.PATH, ...env }, encoding: "utf8" });
}

test("prints the same glyphs as the setup wizard, without escape codes when stdout is not a terminal", () => {
  const lines = render({}).split("\n");
  assert.deepEqual(lines.slice(0, 11), ["┌  T", "│", "◆  Q", "│  g", "│  m", "●  A  B", "▲  W", "✖  E", "ℹ  I", "└  S", ""]);
});

test("NO_COLOR and a missing terminal both give plain text", () => {
  assert.equal(render({ NO_COLOR: "1", COLORTERM: "truecolor" }).includes("\u001b"), false);
});

// A terminal is needed for the color branches: `script` provides a pty.
function renderOnTerminal(env) {
  const script = `. "${root}/scripts/style.sh"; ui_open Q; ui_error E`;
  const envText = Object.entries(env).map(([k, v]) => `${k}='${v}'`).join(" ");
  return execFileSync("script", ["-qec", `env ${envText} sh -c '${script}'`, "/dev/null"], { encoding: "utf8" });
}

test("uses 24-bit ember with COLORTERM=truecolor and 256 colors otherwise", { skip: !hasScript() }, () => {
  assert.ok(renderOnTerminal({ COLORTERM: "truecolor", TERM: "xterm" }).includes("\u001b[38;2;255;138;61m◆"));
  assert.ok(renderOnTerminal({ COLORTERM: "24bit", TERM: "xterm" }).includes("\u001b[38;2;255;138;61m◆"));
  assert.ok(renderOnTerminal({ TERM: "xterm-256color" }).includes("\u001b[38;5;209m◆"));
  assert.equal(renderOnTerminal({ TERM: "xterm", NO_COLOR: "1" }).includes("\u001b"), false);
});

function hasScript() {
  try {
    execFileSync("script", ["--version"], { stdio: "ignore" });
    return true;
  } catch {
    return false;
  }
}
