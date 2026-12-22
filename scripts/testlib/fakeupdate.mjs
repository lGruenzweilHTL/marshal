// A fake `docker` (and friends) for the tests of update.sh: a Marshal install folder as 0.2.0 left it (the real files of the
// 0.2.0 image, kept next to the C# tests), compose, the one-shot containers (`migrate-config`, `init --upgrade`) and the checks.
// The state lives in files of the scenario folder, so a rollback can be seen in them.
import { appendFileSync, cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { root, sandbox, spawnSync } from "./shell.mjs";

export const golden = join(root, "tests", "Marshal.Api.Tests", "Cli", "Setup", "Golden");

const dockerScript = `
echo "$*" >> "$FAKE/calls.log"
case "$1" in
  info) exit 0 ;;
  network) exit 0 ;;
  image) exit 0 ;;
  pull) echo "$2" >> "$FAKE/pulled"; exit 0 ;;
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
    case " $* " in
      *" migrate-config "*)
        [ ! -f "$FAKE/migrate.fail" ] || { echo "migration failed" >&2; exit 1; }
        echo "# migrated" >> "$out/config/marshal.yaml"
        echo "migrated the config"
        exit 0 ;;
      *" init "*)
        grep '^    image:' "$out/compose.yaml" > "$FAKE/image.at.init"
        cp "$FAKE/run.args" "$FAKE/init.args"
        [ ! -f "$FAKE/upgrade.fail" ] || { echo "init failed" >&2; exit 1; }
        [ ! -f "$FAKE/upgrade.compose" ] || cp "$FAKE/upgrade.compose" "$out/compose.yaml"
        [ ! -f "$FAKE/upgrade.new" ] || cp "$FAKE/upgrade.new" "$out/compose.yaml.new"
        [ ! -f "$FAKE/upgrade.config" ] || cp "$FAKE/upgrade.config" "$out/config/marshal.yaml"
        [ ! -f "$FAKE/upgrade.caddyfile" ] || { mkdir -p "$out/caddy"; cp "$FAKE/upgrade.caddyfile" "$out/caddy/Caddyfile"; }
        echo "upgrade output line"
        cp "$FAKE/upgrade.result" "$out/.marshal-upgrade-result"
        exit "$(cat "$FAKE/upgrade.exit" 2>/dev/null || echo 0)" ;;
    esac
    exit 0 ;;
  compose)
    shift
    case "$1" in
      version) exit 0 ;;
      ps)
        case "$*" in
          *"-a -q"*) echo cid1 ;;
          *"--status running"*) [ ! -f "$FAKE/running" ] || echo marshal ;;
        esac
        exit 0 ;;
      up)
        if [ -f "$FAKE/up.fail.once" ]; then rm -f "$FAKE/up.fail.once"; echo "up failed" >&2; exit 1; fi
        touch "$FAKE/running"
        exit 0 ;;
      logs)
        # --since shows only what the new version logged.
        case "$*" in *--since*) cat "$FAKE/logs.since" 2>/dev/null ;; *) cat "$FAKE/logs.out" 2>/dev/null ;; esac
        exit 0 ;;
      exec)
        shift
        [ "$1" != -T ] || shift
        service=$1; shift
        cat >/dev/null 2>&1 </dev/stdin || true
        case "$service $*" in
          "marshal bash"*)
            if [ -f "$FAKE/unhealthy.new" ] && grep -q 'marshal:0.3.0' compose.yaml; then exit 1; fi
            printf 'HTTP/1.0 200 OK\\n'; exit 0 ;;
          "marshal marshal backup"*) echo "Backup of the data:"; echo "/data/backups/20261222-010203"; exit 0 ;;
          "marshal marshal check")
            cat "$FAKE/check.out" 2>/dev/null; exit "$(cat "$FAKE/check.exit" 2>/dev/null || echo 0)" ;;
          "marshal marshal setup-code") cat "$FAKE/setup-code.out"; exit 0 ;;
        esac
        exit 0 ;;
    esac ;;
esac
exit 0
`;

export function scenario({ result = lanResult, compose = "compose-0.2.0.yaml", config = "marshal-0.2.0.yaml" } = {}) {
  const box = sandbox();
  const fake = join(box.dir, "fake");
  mkdirSync(fake);
  const install = join(box.dir, "install");
  mkdirSync(join(install, "config"), { recursive: true });
  writeFileSync(join(install, "compose.yaml"), readFileSync(join(golden, compose)));
  writeFileSync(join(install, "config", "marshal.yaml"), readFileSync(join(golden, config)));
  mkdirSync(join(install, "config", "skills"));
  writeFileSync(join(install, "config", "skills", "mine.md"), "my own skill\n");
  writeFileSync(join(install, "config", "risk.yaml"), "# my rules\n");

  const releases = `[
  {
    "tag_name": "v0.3.0",
    "draft": false,
    "prerelease": false,
    "body": "The 0.3.0 changes."
  },
  {
    "tag_name": "v0.2.0",
    "draft": false,
    "prerelease": false,
    "body": "The 0.2.0 changes."
  }
]
`;
  writeFileSync(join(fake, "releases.json"), releases);
  const stubs = {
    docker: `FAKE=${fake}\n${dockerScript}`,
    sleep: "exit 0",
    uname: "echo Linux",
    ip: 'echo "1.1.1.1 via 10.0.0.1 dev eth0 src 10.0.0.35 uid 1000"',
    hostname: 'if [ "$1" = -s ]; then echo box; else echo box; fi',
    timedatectl: "echo Europe/Vienna",
    ss: 'printf "State Recv-Q Send-Q Local Address:Port Peer Address:Port Process\\nLISTEN 0 4096 0.0.0.0:22 0.0.0.0:*\\nLISTEN 0 4096 0.0.0.0:8080 0.0.0.0:*\\n"; cat "' + fake + '/ss.extra" 2>/dev/null; true',
    df: 'printf "Filesystem 1024-blocks Used Available Capacity Mounted on\\n/dev/x 100 50 41943040 70%% /\\n"',
    curl: `FAKE=${fake}
out=; url=; insecure=0; prev=
for a in "$@"; do
  case "$prev" in -o) out=$a ;; esac
  case "$a" in -sk) insecure=1 ;; http*|file*) url=$a ;; esac
  prev=$a
done
if [ -n "$out" ] && [ "$out" != /dev/null ]; then
  case $url in
    *releases*) cp "$FAKE/releases.json" "$out" ;;
    */update.sh) cp "$FAKE/update.next" "$out" ;;
  esac
  exit 0
fi
mode=down
if [ -f "$FAKE/curl.rules" ]; then
  while read -r pattern m; do case "$url" in *"$pattern"*) mode=$m ;; esac; done < "$FAKE/curl.rules"
fi
case $mode in ok) printf 200 ;; insecure) if [ $insecure = 1 ]; then printf 200; else printf 000; exit 60; fi ;; *) printf 000; exit 7 ;; esac`,
  };
  for (const [name, body] of Object.entries(stubs)) box.stub(name, body);
  writeFileSync(join(fake, "running"), "");
  writeFileSync(join(fake, "upgrade.result"), result);
  writeFileSync(join(fake, "upgrade.compose"), upgradedCompose);
  writeFileSync(join(fake, "setup-code.out"), "The admin account already exists, so no setup code is needed.\n");
  writeFileSync(join(fake, "curl.rules"), "10.0.0.35 insecure\nlocalhost insecure\nmarshal.example.com ok\n");
  writeFileSync(join(fake, "check.out"), "[ok]   models.fast: replied\n[ok]   embedding: ok\n");
  writeFileSync(join(fake, "update.next"), readFileSync(join(root, "update.sh")));
  // update.sh lives in the install folder, as `marshal init` puts it there.
  writeFileSync(join(install, "update.sh"), readFileSync(join(root, "update.sh")), { mode: 0o755 });

  const state = (name, value = "") => writeFileSync(join(fake, name), value);
  const read = (name) => (existsSync(join(fake, name)) ? readFileSync(join(fake, name), "utf8") : "");
  const remove = (name) => rmSync(join(fake, name), { force: true });
  const file = (path) => (existsSync(join(install, path)) ? readFileSync(join(install, path), "utf8") : null);
  const exists = (path) => existsSync(join(install, path));
  const snapshot = () => {
    const out = {};
    const walk = (dir, rel) => {
      for (const entry of readdirSync(dir, { withFileTypes: true })) {
        const path = join(dir, entry.name);
        const name = rel ? `${rel}/${entry.name}` : entry.name;
        if (entry.name === "backups") continue;
        if (entry.isDirectory()) walk(path, name);
        else out[name] = readFileSync(path, "utf8");
      }
    };
    walk(install, "");
    return out;
  };

  function run(args = ["--resumed", "--to", "0.3.0", "--yes"], { env = {}, script = join(install, "update.sh"), cwd = install } = {}) {
    const r = spawnSync("sh", [script, ...args], {
      cwd,
      env: { PATH: box.path, HOME: box.dir, MARSHAL_HEALTH_TIMEOUT: "6", MARSHAL_RELEASES_URL: "file:///releases.json", MARSHAL_ASSET_BASE: "file:///assets", ...env },
      encoding: "utf8",
      timeout: 60000,
    });
    return { out: r.stdout, err: r.stderr, code: r.status };
  }

  return { box, fake, install, state, read, remove, file, exists, snapshot, run, dir: box.dir };
}

// What the 0.3.0 image's `init --upgrade` writes for a LAN install (see the C# tests UpgradeTests): the 0.3.0 layout.
export const upgradedCompose = `# Written by \`marshal init\` for Marshal 0.3.0. Marshal and its data volume, with the secrets in ./secrets as Docker secrets
# (files, never part of ./config). Update with ./update.sh; to pin another version change the image tag.
services:
  marshal:
    image: ghcr.io/lgruenzweilhtl/marshal:0.3.0
    restart: unless-stopped
    ports:
      - "8080:8080"
      - "8443:8443"
    volumes:
      - ./config:/config:ro
      - marshal-data:/data
volumes:
  marshal-data:
`;

export const lanResult = [
  "changed=yes", "layout=upgraded", "https=on", "reach=lan", "http_port=8080", "https_port=8443", "public_url=https://10.0.0.35:8443/",
  "token_url=http://10.0.0.35:8080", "link=https://10.0.0.35:8443/", "link=https://localhost:8443/", "config_editor=no", "",
].join("\n");

export const proxyResult = [
  "changed=yes", "layout=upgraded", "https=no", "reach=proxy", "http_port=8080", "token_url=http://10.0.0.35:8080", "link=https://marshal.example.com/", "config_editor=no", "",
].join("\n");

export { appendFileSync, cpSync };
