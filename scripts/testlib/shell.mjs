// Helpers for the tests of install.sh and update.sh: run the scripts with stubbed commands.
import { execFileSync, spawnSync } from "node:child_process";
import { chmodSync, mkdirSync, mkdtempSync, symlinkSync, writeFileSync, existsSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

export const root = resolve(dirname(fileURLToPath(import.meta.url)), "..", "..");

// The real tools a script may use. Everything else (docker, ip, ss, curl, ...) only exists when a test stubs it.
const tools = [
  "awk", "sed", "grep", "cat", "head", "tail", "tr", "sort", "uniq", "cut", "paste", "id", "mktemp", "rm", "mkdir", "cp", "mv", "ls",
  "date", "sleep", "dirname", "basename", "cmp", "diff", "chmod", "touch", "wc", "printf", "readlink", "true", "false", "env", "expr", "tee", "kill", "sh", "dash", "tty", "stty",
];

export function sandbox() {
  const dir = mkdtempSync(join(tmpdir(), "marshal-sh-"));
  const bin = join(dir, "bin");
  const real = join(dir, "real");
  mkdirSync(bin);
  mkdirSync(real);
  for (const tool of tools) {
    for (const where of ["/usr/bin", "/bin"]) {
      if (existsSync(join(where, tool))) {
        symlinkSync(join(where, tool), join(real, tool));
        break;
      }
    }
  }
  const stub = (name, body) => {
    writeFileSync(join(bin, name), `#!/bin/sh\n${body}\n`);
    chmodSync(join(bin, name), 0o755);
  };
  return { dir, bin, real, stub, path: `${bin}:${real}` };
}

// Runs a shell snippet that has sourced install.sh (functions only) with the sandbox's PATH.
export function runFunctions(box, snippet, env = {}, script = "install.sh") {
  const result = spawnSync("sh", ["-c", `. "${join(root, script)}"; ${snippet}`], {
    env: { PATH: box.path, MARSHAL_INSTALL_LIB: "1", HOME: box.dir, ...env },
    encoding: "utf8",
    timeout: 60000,
  });
  return { out: result.stdout, err: result.stderr, code: result.status };
}

export { execFileSync, spawnSync };
