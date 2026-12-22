// A fake `docker` and friends that simulate just enough of the host for install.sh: the wizard container, compose, ollama,
// `marshal check|setup-code|tokens`. The state lives in files of the scenario folder, so a second run sees the first.
import { chmodSync, existsSync, mkdirSync, readFileSync, rmSync, writeFileSync, appendFileSync } from "node:fs";
import { join } from "node:path";
import { sandbox, spawnSync, root } from "./shell.mjs";

const dockerScript = `
echo "$*" >> "$FAKE/calls.log"
case "$1" in
  info)
    case "$*" in
      *Runtimes*) cat "$FAKE/runtimes" 2>/dev/null; exit 0 ;;
      *DockerRootDir*) echo "$FAKE"; exit 0 ;;
    esac
    exit 0 ;;
  network) exit 0 ;;
  ps) cat "$FAKE/project_dirs" 2>/dev/null; exit 0 ;;
  image) grep -qx "$3" "$FAKE/images" 2>/dev/null; exit $? ;;
  pull) echo "$2" >> "$FAKE/images"; echo "Pulling $2"; [ ! -f "$FAKE/pull.fail" ] || exit 1; exit 0 ;;
  inspect) cat "$FAKE/container_state" 2>/dev/null || echo "running false 0"; exit 0 ;;
  run)
    out=
    prev=
    : > "$FAKE/run.args"
    for a in "$@"; do
      echo "$a" >> "$FAKE/run.args"
      case "$prev" in -v) case "$a" in *:/out) out=\${a%:/out} ;; esac ;; esac
      prev=$a
    done
    status=0
    [ ! -f "$FAKE/wizard.exit" ] || status=$(cat "$FAKE/wizard.exit")
    echo "wizard output line"
    if [ "$status" = 0 ] || [ "$status" = 3 ]; then
      cp "$FAKE/result" "$out/.marshal-install-result"
      touch "$out/compose.yaml"
    fi
    exit "$status" ;;
  compose)
    shift
    case "$1" in
      version) exit 0 ;;
      config) case "$*" in *--images*) cat "$FAKE/images_needed" 2>/dev/null ;; *) echo "name: install" ;; esac; exit 0 ;;
      ps)
        case "$*" in
          *"-a -q"*) [ ! -f "$FAKE/running" ] && [ ! -f "$FAKE/container_state" ] || echo cid1 ;;
          *"--status running"*) [ ! -f "$FAKE/running" ] || echo marshal; [ ! -f "$FAKE/caddy_running" ] || echo caddy ;;
          *--services*) echo marshal; [ ! -f "$FAKE/caddy_running" ] || echo caddy ;;
          *) echo "NAME      STATE"; echo "marshal   $(cut -d' ' -f1 "$FAKE/container_state" 2>/dev/null || echo running)" ;;
        esac
        exit 0 ;;
      up)
        [ ! -f "$FAKE/up.fail" ] || { echo "up failed" >&2; exit 1; }
        case "$*" in
          *ollama*) touch "$FAKE/ollama_up" ;;
          *) touch "$FAKE/running"; [ ! -f "$FAKE/up_makes_healthy" ] || touch "$FAKE/healthy" ;;
        esac
        exit 0 ;;
      restart) [ ! -f "$FAKE/restart_makes_healthy" ] || touch "$FAKE/healthy"; exit 0 ;;
      logs) cat "$FAKE/logs.out" 2>/dev/null; exit 0 ;;
      exec)
        shift
        [ "$1" != -T ] || shift
        service=$1; shift
        cat >/dev/null 2>&1 </dev/stdin || true
        case "$service $*" in
          "marshal bash"*) if [ -f "$FAKE/healthy" ]; then printf 'HTTP/1.0 200 OK\\n'; exit 0; fi; exit 1 ;;
          "marshal marshal check")
            cat "$FAKE/check.out" 2>/dev/null; exit "$(cat "$FAKE/check.exit" 2>/dev/null || echo 0)" ;;
          "marshal marshal setup-code") cat "$FAKE/setup-code.out"; exit 0 ;;
          "marshal marshal tokens list") cat "$FAKE/tokens.list" 2>/dev/null; exit 0 ;;
          "marshal marshal tokens create"*)
            [ ! -f "$FAKE/token.fail" ] || exit 1
            printf "Created token 'home-assistant' (id) with scopes: conversation\\ntok-SECRET-VALUE\\nStore it now; it is not shown again.\\n"; exit 0 ;;
          "ollama ollama list")
            [ ! -f "$FAKE/ollama.down" ] || exit 1
            echo "NAME ID SIZE MODIFIED"; cat "$FAKE/ollama.models" 2>/dev/null; exit 0 ;;
          "ollama ollama pull "*)
            model=$3
            echo "pulling manifest for $model"
            if grep -qx "$model" "$FAKE/pull.fail.models" 2>/dev/null; then echo "Error: pull failed" >&2; exit 1; fi
            echo "$model abc 100MB now" >> "$FAKE/ollama.models"
            exit 0 ;;
        esac
        exit 0 ;;
    esac ;;
esac
exit 0
`;

export function scenario({ result = defaultResult, extra = {} } = {}) {
  const box = sandbox();
  const fake = join(box.dir, "fake");
  mkdirSync(fake);
  const stubs = {
    docker: `FAKE=${fake}\n${dockerScript}`,
    sleep: "exit 0",
    uname: "echo Linux",
    ip: 'echo "1.1.1.1 via 10.0.0.1 dev eth0 src 10.0.0.35 uid 1000"',
    hostname: 'if [ "$1" = -s ]; then echo box; else echo box; fi',
    timedatectl: "echo Europe/Vienna",
    ss: 'printf "State Recv-Q Send-Q Local Address:Port Peer Address:Port Process\\nLISTEN 0 4096 0.0.0.0:22 0.0.0.0:*\\n"',
    df: 'printf "Filesystem 1024-blocks Used Available Capacity Mounted on\\n/dev/x 100 50 41943040 70%% /\\n"',
    curl: `FAKE=${fake}
url=
insecure=0
for a in "$@"; do case "$a" in -sk) insecure=1 ;; http*) url=$a ;; esac; done
mode=down
if [ -f "$FAKE/curl.rules" ]; then
  while read -r pattern m; do case "$url" in *"$pattern"*) mode=$m ;; esac; done < "$FAKE/curl.rules"
fi
case $mode in ok) printf 200 ;; insecure) if [ $insecure = 1 ]; then printf 200; else printf 000; exit 60; fi ;; *) printf 000; exit 7 ;; esac`,
    ...extra,
  };
  for (const [name, body] of Object.entries(stubs)) box.stub(name, body);
  writeFileSync(join(fake, "result"), result);
  writeFileSync(join(fake, "setup-code.out"), "Setup code for the admin account (it works once; a new call replaces it):\nABCDEFGHIJ\nOpen /setup in the browser and enter it there.\n");
  writeFileSync(join(fake, "curl.rules"), "10.0.0.35 ok\nlocalhost ok\nmarshal.example.com ok\n");
  writeFileSync(join(fake, "up_makes_healthy"), "");
  writeFileSync(join(fake, "check.out"), "[ok]   models.fast: replied\n[ok]   embedding: ok\n");
  const state = (name, value = "") => writeFileSync(join(fake, name), value);
  const read = (name) => (existsSync(join(fake, name)) ? readFileSync(join(fake, name), "utf8") : "");
  const remove = (name) => rmSync(join(fake, name), { force: true });
  const append = (name, text) => appendFileSync(join(fake, name), text);
  const install = join(box.dir, "install");

  function run(args = [], { env = {}, input, detached = false } = {}) {
    const result = spawnSync("sh", [join(root, "install.sh"), ...args], {
      env: { PATH: box.path, HOME: box.dir, MARSHAL_HEALTH_TIMEOUT: "6", MARSHAL_TTY: join(box.dir, "no-tty"), ...env },
      encoding: "utf8",
      input,
      timeout: 60000,
    });
    return { out: result.stdout, err: result.stderr, code: result.status };
  }

  return { box, fake, install, state, read, remove, append, run, dir: box.dir };
}

export const defaultResult = [
  "changed=yes", "reach=lan", "http_port=8080", "https_port=8443", "public_url=https://10.0.0.35:8443/",
  "token_url=http://10.0.0.35:8080", "link=https://10.0.0.35:8443/", "link=https://localhost:8443/",
  "ollama_model=smollm2:135m", "ollama_model=all-minilm", "config_editor=yes", "",
].join("\n");

export const baseArgs = (s, more = []) => ["--dir", s.install, "--version", "0.3.0", ...more, "--", "--non-interactive"];
